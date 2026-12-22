//! Frame pacing: the title sets a frame interval and waits for each frame
//! to begin. Ours is a clock started by the first interval set, ticking
//! once per interval; the token is the frame number. Each event kind
//! (origin, vblank, flip) happens once per tick, so two waits for the same
//! kind never end on the same tick: the title polls the origin
//! with "token on time-out" (starting its next frame at once) and is paced
//! by a blocking wait for the flip before each present.
//!
//! shortcut: event offsets are ignored (every event is at the tick); tie
//! the clock to presentation if a title paces by them.
#![allow(clippy::not_unsafe_ptr_arg_deref)]

use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, Instant};

use crate::object::{HRESULT, S_FALSE, S_OK, This};

/// What a wait returns when its time is up first.
const TIMEOUT: HRESULT = S_FALSE;
/// The frame-origin event: the one that starts frames and makes tokens.
const ORIGIN: u32 = 0;
/// Make the frame's token even if the wait times out (the title starts the
/// frame early).
const TOKEN_ON_TIMEOUT: u32 = 2;
const SIXTIETH: Duration = Duration::from_micros(16_667);

/// LOCAL (11/26): `SANGRIAVI_FPS_CAP`. Unset: the title's own interval (60 frames a second with the
/// loader's frame-rate patch, `sangriavi-loader`'s `vipatch.rs`, which is always on; 30 without it);
/// `0`: none (ticks half a millisecond apart); `n`: n frames a second. The F1 menu
/// changes it while running ([`set_cap`]). -1: not read yet; 0: the title's; else microseconds.
static CAP_US: std::sync::atomic::AtomicI64 = std::sync::atomic::AtomicI64::new(-1);

fn parse_cap(value: Option<&str>) -> i64 {
    match value.map(str::trim).and_then(|v| v.parse::<u32>().ok()) {
        None => 0,
        Some(0) => 500,
        Some(n) => (1_000_000 / i64::from(n)).max(500),
    }
}

/// The interval ticks are apart: the title's, or the cap's when one is set.
fn capped(asked: Duration) -> Duration {
    let mut us = CAP_US.load(Ordering::Relaxed);
    if us < 0 {
        us = parse_cap(std::env::var("SANGRIAVI_FPS_CAP").ok().as_deref());
        CAP_US.store(us, Ordering::Relaxed);
    }
    if us == 0 { asked } else { Duration::from_micros(us as u64) }
}

/// The cap changed (the F1 menu): the clock goes on from now with the new interval.
#[allow(dead_code)]
pub(crate) fn set_cap(value: &str) {
    CAP_US.store(parse_cap(Some(value).filter(|v| !v.is_empty())), Ordering::Relaxed);
    let first = LAST.iter().map(|t| t.load(Ordering::Relaxed)).max().unwrap_or(0);
    if let Some(c) = clock().as_mut() {
        c.start = Instant::now();
        c.first = first;
        c.interval = capped(c.asked);
        tracing::info!(asked = ?c.asked, interval = ?c.interval, "frame interval: the cap changed");
    }
}

struct Clock {
    start: Instant,
    /// What the title asked for.
    asked: Duration,
    /// What ticks are apart ([`capped`]).
    interval: Duration,
    /// The tick number at `start` (ticks go on across interval changes).
    first: u64,
}

static CLOCK: Mutex<Option<Clock>> = Mutex::new(None);
static FRAME: AtomicU64 = AtomicU64::new(0);

fn clock() -> std::sync::MutexGuard<'static, Option<Clock>> {
    CLOCK.lock().unwrap_or_else(|e| e.into_inner())
}

/// Device method: a frame every `length` microseconds. The period is how
/// many intervals a frame may take to reach the display (pipeline depth),
/// not part of the rate.
pub(crate) extern "system" fn set_interval(
    _: This,
    _output: This,
    length: u32,
    _period: u32,
    _flags: u32,
) -> HRESULT {
    let interval = match length {
        0 => SIXTIETH,
        us => Duration::from_micros(u64::from(us)),
    };
    let asked = interval;
    let interval = capped(asked);
    tracing::info!(?asked, ?interval, "frame interval (SANGRIAVI_FPS_CAP: unset the title's, 0 none, n frames a second)");
    // A new interval starts from now, after the last tick handed out.
    let first = LAST
        .iter()
        .map(|t| t.load(Ordering::Relaxed))
        .max()
        .unwrap_or(0);
    *clock() = Some(Clock {
        start: Instant::now(),
        asked,
        interval,
        first,
    });
    S_OK
}

/// Device method: events are scheduled at every tick.
pub(crate) extern "system" fn schedule(
    _: This,
    _kind: u32,
    _offset: u32,
    _list: *const u8,
    _flags: u32,
) -> HRESULT {
    S_OK
}

/// Frames begun so far (frame waits that ended).
pub(crate) fn current() -> u64 {
    FRAME.load(Ordering::Relaxed)
}

/// For tests of what is done once a frame.
#[cfg(test)]
pub(crate) fn test_advance() {
    FRAME.fetch_add(1, Ordering::Relaxed);
}

/// Per event kind (origin, vblank, flip and later kinds): the last tick a
/// wait for it ended on.
static LAST: [AtomicU64; 3] = [const { AtomicU64::new(0) }; 3];

fn last(kind: u32) -> &'static AtomicU64 {
    &LAST[(kind as usize).min(LAST.len() - 1)]
}

/// The next tick after now and after the last one a wait for `kind` ended
/// on (an event happens once per tick: a wait woken a little early must not
/// let the next one end on the same tick), and how long until it.
fn next_tick(kind: u32) -> (u64, Duration) {
    let mut clock = clock();
    let c = clock.get_or_insert_with(|| Clock {
        start: Instant::now(),
        asked: SIXTIETH,
        interval: capped(SIXTIETH),
        first: 0,
    });
    let elapsed = c.start.elapsed().as_nanos();
    let interval = c.interval.as_nanos().max(1);
    let tick =
        (c.first + (elapsed / interval + 1) as u64).max(last(kind).load(Ordering::Relaxed) + 1);
    let at = u128::from(tick - c.first) * interval;
    (
        tick,
        Duration::from_nanos(at.saturating_sub(elapsed) as u64),
    )
}

/// Device method: blocks until the next tick (or the time-out); an origin
/// wait then hands out the new frame's token. Other events keep the token
/// the title passes. Ticks are absolute (start plus whole intervals), so
/// lateness never accumulates.
pub(crate) extern "system" fn wait(
    _: This,
    kind: u32,
    timeout_ms: u32,
    _list: *const u8,
    flags: u32,
    token: *mut u64,
) -> HRESULT {
    let origin = kind == ORIGIN;
    let (mut tick, mut wait) = next_tick(kind);
    let limit = Duration::from_millis(u64::from(timeout_ms));
    // A blocking wait for an event that has happened since the last wait
    // for it ended (a frame took longer than a tick) ends at once, on the
    // tick that passed: sleeping on to the next one cost 17 ms of every
    // 730 ms frame (run 58: "2.0 frame waits sleeping 16.8 ms"). Polls (a
    // time-out shorter than a tick) answer as before.
    // `SANGRIAVI_LATE_WAITS=1` sleeps to the next tick, as before.
    static SLEEP: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    if !*SLEEP.get_or_init(|| std::env::var_os("SANGRIAVI_LATE_WAITS").is_some_and(|v| v == "1"))
        && limit >= wait
        && tick > last(kind).load(Ordering::Relaxed) + 1
    {
        tick -= 1;
        wait = Duration::ZERO;
    }
    let _called = crate::timeline::span("the title's frame wait");
    let sleep_dur = if wait > limit { limit } else { wait };
    let hr = if wait > limit {
        high_res_sleep(sleep_dur);
        TIMEOUT
    } else {
        let extra = adaptive_hold(kind, sleep_dur);
        high_res_sleep(sleep_dur + extra);
        last(kind).fetch_max(tick, Ordering::Relaxed);
        S_OK
    };
    #[cfg(all(windows, feature = "diagnostics"))]
    {
        use crate::copystat::{C, add};
        add(C::PaceWaits, 1);
        add(C::PaceUs, wait.min(limit).as_micros() as u64);
    }
    // A frame begun on a time-out takes no tick: its flip still does.
    if origin && (hr == S_OK || flags & TOKEN_ON_TIMEOUT != 0) {
        // SangriaVI: with frame generation, where the title begins a frame Reflex's frame may begin
        // (its sleep and simulation start with `SANGRIAVI_FG_MARKERS=1`).
        #[cfg(windows)]
        crate::fg::frame_begins();
        // Tokens count frames (consecutive), not ticks.
        let frame = FRAME.fetch_add(1, Ordering::Relaxed) + 1;
        if !token.is_null() {
            // SAFETY: checked non-null; the title passes its token.
            unsafe { token.write(frame) };
        }
    }
    #[cfg(feature = "diagnostics")]
    tracing::debug!(
        kind,
        timeout_ms,
        flags,
        hr,
        tick,
        wait_us = wait.as_micros() as u64,
        frame = current(),
        "frame wait"
    );
    hr
}

/// Device method: no statistics are kept, so none are returned.
pub(crate) extern "system" fn statistics(
    _: This,
    _token: u64,
    _kinds: u32,
    count: *mut u32,
    _out: *mut u8,
) -> HRESULT {
    if !count.is_null() {
        // SAFETY: checked non-null.
        unsafe { count.write(0) };
    }
    S_OK
}

/// SangriaVI (VODKA v0.9.0-rc.4 #2566): High-resolution Windows waitable timer
/// (`CREATE_WAITABLE_TIMER_HIGH_RESOLUTION`) + short spin tail for sub-ms frame pacing.
fn high_res_sleep(dur: Duration) {
    if dur.is_zero() {
        return;
    }
    #[cfg(windows)]
    {
        use std::cell::Cell;
        use windows_sys::Win32::Foundation::{CloseHandle, HANDLE};
        use windows_sys::Win32::System::Threading::{
            CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, CreateWaitableTimerExW, SetWaitableTimerEx,
            WaitForSingleObject,
        };
        const TIMER_ALL_ACCESS: u32 = 0x1F0003;
        struct TimerHandle(HANDLE);
        impl Drop for TimerHandle {
            fn drop(&mut self) {
                if !self.0.is_null() {
                    // SAFETY: owned waitable timer handle.
                    unsafe { CloseHandle(self.0) };
                }
            }
        }
        thread_local! {
            static TIMER: Cell<HANDLE> = const { Cell::new(std::ptr::null_mut()) };
            static _DROP: std::cell::RefCell<Option<TimerHandle>> = const { std::cell::RefCell::new(None) };
        }
        let target = Instant::now() + dur;
        // Sleep via high-res waitable timer up to 500 us before deadline.
        if dur > Duration::from_micros(600) {
            let coarse = dur - Duration::from_micros(500);
            let h = TIMER.with(|c| {
                let cur = c.get();
                if !cur.is_null() {
                    return cur;
                }
                // SAFETY: plain Windows timer creation.
                let created = unsafe {
                    CreateWaitableTimerExW(
                        std::ptr::null(),
                        std::ptr::null(),
                        CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
                        TIMER_ALL_ACCESS,
                    )
                };
                if !created.is_null() {
                    c.set(created);
                    _DROP.with(|d| *d.borrow_mut() = Some(TimerHandle(created)));
                }
                created
            });
            if !h.is_null() {
                // Negative 100-ns intervals = relative due time.
                let due: i64 = -((coarse.as_nanos() / 100).max(1) as i64);
                // SAFETY: valid timer handle and stack due time.
                let ok = unsafe {
                    SetWaitableTimerEx(h, &due, 0, None, std::ptr::null(), std::ptr::null(), 0)
                };
                if ok != 0 {
                    // SAFETY: valid timer handle.
                    unsafe { WaitForSingleObject(h, u32::MAX) };
                } else {
                    std::thread::sleep(coarse);
                }
            } else {
                std::thread::sleep(coarse);
            }
        }
        while Instant::now() < target {
            std::hint::spin_loop();
        }
        return;
    }
    #[cfg(not(windows))]
    std::thread::sleep(dur);
}

/// SangriaVI Adaptive Smooth Frame Pacer (`SANGRIAVI_FRAME_PACING`, default ON, `0` disables).
/// Smooths CPU/GPU-bound flip-to-flip sawtooths while resetting across >250 ms hitches
/// and suspending automatically when Frame Generation is active.
fn adaptive_hold(kind: u32, base_wait: Duration) -> Duration {
    const FLIP: u32 = 2;
    if kind != FLIP {
        return Duration::ZERO;
    }
    static ENABLED: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    if !*ENABLED.get_or_init(|| std::env::var_os("SANGRIAVI_FRAME_PACING").is_none_or(|v| v != "0")) {
        return Duration::ZERO;
    }
    #[cfg(windows)]
    if crate::fg::active() {
        return Duration::ZERO;
    }
    struct Pacer {
        last_flip: Option<Instant>,
        ema_us: f64,
    }
    static PACER: Mutex<Pacer> = Mutex::new(Pacer { last_flip: None, ema_us: 0.0 });
    let now = Instant::now();
    let mut p = PACER.lock().unwrap_or_else(|e| e.into_inner());
    let mut hold = Duration::ZERO;
    if let Some(prev) = p.last_flip {
        let dt_us = now.duration_since(prev).as_micros() as f64;
        // Reset pacing history across >250 ms hitches so we never stall after a spike.
        if dt_us > 250_000.0 || p.ema_us <= 0.0 {
            p.ema_us = dt_us.min(250_000.0);
        } else {
            // Only apply gentle smoothing in the 15-80 FPS zone (12.5 ms .. 66 ms).
            if p.ema_us >= 12_500.0 && p.ema_us <= 66_000.0 && base_wait == Duration::ZERO {
                let target_us = p.ema_us * 0.94;
                if dt_us < target_us {
                    let diff = (target_us - dt_us).min(6_000.0);
                    if diff > 400.0 {
                        hold = Duration::from_micros(diff as u64);
                    }
                }
            }
            p.ema_us = p.ema_us * 0.85 + (dt_us + hold.as_micros() as f64) * 0.15;
        }
    }
    p.last_flip = Some(now + hold);
    hold
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn waits_end_on_ticks_and_count_frames() {
        let null = std::ptr::null();
        assert_eq!(set_interval(null, null, 2_000, 1, 0), S_OK);
        let mut first = 0;
        assert_eq!(wait(null, 0, 1_000, std::ptr::null(), 0, &mut first), S_OK);
        let before = Instant::now();
        let mut second = 0;
        assert_eq!(wait(null, 0, 1_000, std::ptr::null(), 0, &mut second), S_OK);
        assert!(second > first);
        // At the tick, not at the time-out (a busy PC may wake it late).
        assert!(before.elapsed() <= Duration::from_millis(500));
        assert_eq!(wait(null, 0, 0, std::ptr::null(), 0, &mut second), TIMEOUT);
        // Tokens count frames, a frame started early on a time-out too.
        let mut early = 0;
        let flags = TOKEN_ON_TIMEOUT;
        assert_eq!(
            wait(null, 0, 0, std::ptr::null(), flags, &mut early),
            TIMEOUT
        );
        let mut next = 0;
        assert_eq!(wait(null, 0, 1_000, std::ptr::null(), 0, &mut next), S_OK);
        assert!(early == second + 1 && next == early + 1);
        assert!(LAST[0].load(Ordering::Relaxed) >= 2);

        // The title's loop (the clock is global, so in the same test): an
        // origin poll that times out (and starts the frame), then a
        // blocking flip wait. Each flip takes its own tick.
        const FLIP: u32 = 2;
        // (The ticks are far apart, and it may take a few tries: a busy PC
        // wakes a wait tens of milliseconds late at times.)
        assert_eq!(set_interval(null, null, 60_000, 3, 0), S_OK);
        let mut token = 0;
        let mut four = || -> Vec<u64> {
            (0..4)
                .map(|_| {
                    let _ = wait(null, 0, 0, std::ptr::null(), TOKEN_ON_TIMEOUT, &mut token);
                    assert_eq!(
                        wait(null, FLIP, u32::MAX, std::ptr::null(), 0, &mut token),
                        S_OK
                    );
                    LAST[2].load(Ordering::Relaxed)
                })
                .collect()
        };
        let mut flips = four();
        for _ in 0..10 {
            if flips.windows(2).all(|w| w[1] == w[0] + 1) {
                break;
            }
            flips = four();
        }
        assert!(flips.windows(2).all(|w| w[1] == w[0] + 1), "{flips:?}");
        // Even when a flip wait begins on the tick another just ended on.
        let (tick, _) = next_tick(FLIP);
        assert!(tick > flips[3]);
    }
}
