//! Ported from 2archiver/Shiraz (`dd7693076e`, GPL-3.0-or-later):
//! Render targets, UAV textures and the ~314 colour copies of depth textures
//! (`crate::resource::Twin`) created during world load sit in VRAM even after
//! the title stops touching them (map, scopes, previous area effects, unused
//! depth twins). On an overfull 2–4 GB card, Windows WDDM then evicts hot
//! active textures over PCIe instead.
//!
//! Every command list use marks the texture via [`Rank::used`]. Any tracked
//! picture or depth twin that no list has named for [`REST`] seconds of active
//! 3D play (`draws >= WORLD`) is demoted to `D3D12_RESIDENCY_PRIORITY_LOW` so
//! WDDM evicts it before active frame textures (`NORMAL`). Nothing is freed,
//! moved or copied, and no address or view changes. The first command list
//! that names a resting texture restores its priority immediately.
//!
//! `SANGRIAVI_RESTING=0` disables this optimization.
use std::sync::atomic::{AtomicU8, AtomicU32, AtomicU64, Ordering::Relaxed};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError, Weak};

use windows::Win32::Graphics::Direct3D12::{
    D3D12_RESIDENCY_PRIORITY, D3D12_RESIDENCY_PRIORITY_HIGH, D3D12_RESIDENCY_PRIORITY_LOW,
    D3D12_RESIDENCY_PRIORITY_NORMAL, ID3D12Device1, ID3D12Pageable,
};
use windows::core::Interface;

use crate::resource::HostTexture;

/// Seconds of 3D play without a command-list reference before demotion.
const REST: u32 = 15;
/// Seconds of 3D play between sweeps.
const EVERY: u32 = 5;
/// Minimum texture size worth a kernel residency-priority call (128 KiB).
const LEAST: u64 = 128 << 10;
/// Minimum draws/frame to count as active 3D world (skip menus/loading).
const WORLD: u64 = 500;
/// Resource flags for render targets, depth-stencil, or unordered access.
const RT_DSV_UAV: u32 = 0x1 | 0x2 | 0x4;

static NOW: AtomicU32 = AtomicU32::new(1);

const KEPT: u8 = 1;
const RESTS: u8 = 2;

#[derive(Default)]
pub(crate) struct Rank {
    used: AtomicU32,
    is: AtomicU8,
}

impl Rank {
    /// Marks the texture as referenced by a command list now.
    /// Returns `true` if it was resting and must be promoted back.
    #[inline]
    pub(crate) fn used(&self) -> bool {
        let now = NOW.load(Relaxed);
        if self.used.load(Relaxed) != now {
            self.used.store(now, Relaxed);
        }
        self.is.load(Relaxed) == RESTS
    }

    fn may_rest(&self, now: u32) -> bool {
        self.is.load(Relaxed) == KEPT && now.saturating_sub(self.used.load(Relaxed)) >= REST
    }
}

struct Entry {
    copy: Weak<HostTexture>,
    twin: bool,
}

static ALL: Mutex<Vec<Entry>> = Mutex::new(Vec::new());
static SETTING: Mutex<()> = Mutex::new(());
static BACK: AtomicU64 = AtomicU64::new(0);

fn held<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(PoisonError::into_inner)
}

fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        let enabled = std::env::var_os("SANGRIAVI_RESTING").is_none_or(|v| v != "0");
        if enabled {
            tracing::info!(
                "card memory: idle RTs/UAVs/depth-twins unused for {REST}s demoted to WDDM LOW priority on full VRAM (Shiraz dd7693076e; SANGRIAVI_RESTING=0 disables)"
            );
        }
        enabled
    })
}

fn restored_priority() -> D3D12_RESIDENCY_PRIORITY {
    static HIGH: OnceLock<bool> = OnceLock::new();
    if *HIGH.get_or_init(|| std::env::var_os("SANGRIAVI_RESIDENCY_PRIORITY").is_some_and(|v| v == "1")) {
        D3D12_RESIDENCY_PRIORITY_HIGH
    } else {
        D3D12_RESIDENCY_PRIORITY_NORMAL
    }
}

fn set_priority(copy: &HostTexture, prio: D3D12_RESIDENCY_PRIORITY) {
    let Some(host) = crate::host::host() else {
        return;
    };
    let Ok(dev1) = host.device.cast::<ID3D12Device1>() else {
        return;
    };
    let Ok(pageable) = copy.texture.cast::<ID3D12Pageable>() else {
        return;
    };
    let obj = Some(pageable);
    // SAFETY: live ID3D12Device1 and ID3D12Pageable resource.
    unsafe {
        let _ = dev1.SetResidencyPriority(1, &obj, &prio);
    }
}

fn made(copy: &Arc<HostTexture>, twin: bool) {
    if copy.bytes() < LEAST || !on() {
        return;
    }
    copy.rank.used();
    copy.rank.is.store(KEPT, Relaxed);
    held(&ALL).push(Entry {
        copy: Arc::downgrade(copy),
        twin,
    });
}

/// Registers a committed GPU-owned RT/DSV/UAV texture for idle demotion.
pub(crate) fn picture(copy: &Arc<HostTexture>) {
    if copy.flags() & RT_DSV_UAV != 0 {
        made(copy, false);
    }
}

/// Registers a depth texture's colour/plane twin for idle demotion.
pub(crate) fn twin(copy: &Arc<HostTexture>) {
    made(copy, true);
}

/// Restores priority when a command list references a resting texture again.
#[cold]
pub(crate) fn back(copy: &HostTexture) {
    let _setting = held(&SETTING);
    if copy.rank.is.compare_exchange(RESTS, KEPT, Relaxed, Relaxed).is_ok() {
        BACK.fetch_add(1, Relaxed);
        set_priority(copy, restored_priority());
    }
}

fn look(now: u32) {
    let mut due: Vec<Arc<HostTexture>> = Vec::new();
    held(&ALL).retain(|e| match e.copy.upgrade() {
        Some(copy) => {
            if copy.rank.may_rest(now) {
                due.push(copy);
            }
            true
        }
        None => false,
    });
    for copy in due {
        let _setting = held(&SETTING);
        if copy.rank.may_rest(now) {
            copy.rank.is.store(RESTS, Relaxed);
            set_priority(&copy, D3D12_RESIDENCY_PRIORITY_LOW);
        }
    }
}

/// Called once per second from `Meter::frame` with the average draws/frame.
pub(crate) fn tick(draws: u64) {
    if draws < WORLD || !on() {
        return;
    }
    let now = NOW.fetch_add(1, Relaxed) + 1;
    if now % EVERY == 0 {
        let full = crate::host::host()
            .and_then(|h| h.video_memory())
            .is_some_and(|[used, budget, _, _]| budget != 0 && used >= budget / 10 * 9);
        if full {
            look(now);
        }
    }
    if now % 30 == 0 {
        tracing::info!("resting VRAM: {}", summary());
    }
}

pub(crate) fn summary() -> String {
    let mut of = [[0u64; 2]; 4];
    for e in held(&ALL).iter() {
        let Some(copy) = e.copy.upgrade() else {
            continue;
        };
        let base = 2 * usize::from(e.twin);
        of[base][0] += 1;
        of[base][1] += copy.bytes();
        if copy.rank.is.load(Relaxed) == RESTS {
            of[base + 1][0] += 1;
            of[base + 1][1] += copy.bytes();
        }
    }
    let mb = |i: usize| of[i][1] >> 20;
    format!(
        "{} MB in {} of {} MB in {} RTs/UAVs at LOW; {} MB in {} of {} MB in {} depth twins at LOW; {} woke up",
        mb(1),
        of[1][0],
        mb(0),
        of[0][0],
        mb(3),
        of[3][0],
        mb(2),
        of[2][0],
        BACK.load(Relaxed),
    )
}
