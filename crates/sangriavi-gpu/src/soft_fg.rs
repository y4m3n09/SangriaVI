//! Universal FL 11_0 2x Frame Generation (`SANGRIAVI_SOFT_FG=1|2`) — v6.1.
//!
//! Pure D3D12 Shader Model 5.1 (`vs_5_1` / `ps_5_1`) HUD-less motion-compensated
//! temporal frame interpolation right in the presenter path — zero RTX / Optical
//! Flow / SM 6.x / WaveOps dependency, working on ANY D3D12 Feature Level 11_0
//! GPU (including Maxwell 1 GTX 750 Ti 2 GB) with only ~7–11 MB VRAM.
//!
//! - `0` / unset: OFF.
//! - `1`: 2x HUD-Less RAGE-MV Bidirectional Synthesis — warps ONLY the pure 3D
//!   scene (`planes[0]`) using RAGE's verified per-pixel `R16G16_FLOAT` motion
//!   vectors (9-tap foreground dilation + C-infinity smooth cap + bidirectional
//!   photo-consistency check), then composites `planes[1]` (subtitles, minimap,
//!   prompts) razor-sharp on top! On 2D menus/loading screens with no MVs, does
//!   NOT fake-double (honest native presentation).
//! - `2`: 2x Ultra-Fast Clamped Blend on HUD-less 3D + crisp `planes[1]` overlay.
//!
//! Pacing (Zero-Stutter GPU-Fence Pacer):
//! - Measures the TRUE GPU-completion-to-GPU-completion interval (`gpu_ema_ms`)
//!   inside the pacer thread when `F_{N-0.5}`'s GPU fence completes.
//! - Schedules `F_N`'s `Present()` at `t_gpu + gpu_ema_ms * 0.48`.
//! - On Frame N+1, `wait_for_pending()` waits cleanly for `F_N` to flip (instead
//!   of cancelling it early!), costing 0 ms of GPU throughput (Frame N+1's 3D
//!   lists are already queued on the GPU!) while guaranteeing evenly spaced
//!   physical monitor flips.

use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{Arc, Condvar, Mutex};
use std::time::{Duration, Instant};

use windows::Win32::Foundation::{CloseHandle, HANDLE, RECT};
use windows::Win32::Graphics::Direct3D::D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST;
use windows::Win32::Graphics::Direct3D::Fxc::D3DCompile;
use windows::Win32::Graphics::Direct3D::ID3DBlob;
use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::Graphics::Dxgi::{DXGI_PRESENT, DXGI_PRESENT_ALLOW_TEARING, IDXGISwapChain3};
use windows::Win32::System::Threading::{
    CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, CreateEventW, CreateWaitableTimerExW, SetEvent,
    SetWaitableTimerEx, WaitForMultipleObjects, WaitForSingleObject,
};
use windows::core::{PCSTR, s};

use crate::host::{Host, transition};

/// 0 = OFF, 1 = 2x Smooth 3x3 Clamped, 2 = 2x Fast 5-Tap Clamped; u32::MAX = unread.
static MODE: AtomicU32 = AtomicU32::new(u32::MAX);
/// True once `SoftFg` has actually presented an interpolated frame in this session.
static RUNNING: AtomicBool = AtomicBool::new(false);

fn parse_mode(value: Option<&str>) -> u32 {
    match value.map(str::trim) {
        Some("1") | Some("on") | Some("ON") | Some("motion") => 1,
        Some("2") | Some("fast") | Some("FAST") => 2,
        _ => 0,
    }
}

/// Requested `SANGRIAVI_SOFT_FG` mode (`0` off, `1` smooth clamped 2x, `2` fast clamped 2x).
pub(crate) fn mode() -> u32 {
    let cur = MODE.load(Ordering::Relaxed);
    if cur != u32::MAX {
        return cur;
    }
    let parsed = parse_mode(std::env::var("SANGRIAVI_SOFT_FG").ok().as_deref());
    MODE.store(parsed, Ordering::Relaxed);
    if parsed != 0 {
        tracing::info!(
            mode = parsed,
            "universal FL 11_0 2x frame generation enabled (SANGRIAVI_SOFT_FG=1 smooth, 2 fast, 0 off)"
        );
    }
    parsed
}

/// Live toggle from the F1 settings menu.
pub(crate) fn set_mode(value: &str) {
    let parsed = parse_mode(Some(value));
    MODE.store(parsed, Ordering::Relaxed);
    if parsed == 0 {
        RUNNING.store(false, Ordering::Relaxed);
    }
    tracing::info!(mode = parsed, "universal FL 11_0 frame generation changed");
}

/// Whether universal 2x frame generation is currently active (requested and neither DLSS-G nor FSR 3 FG is active).
pub(crate) fn active() -> bool {
    mode() != 0 && !crate::fg::active() && !crate::fsr::live_swap_chain()
}

/// Whether `SANGRIAVI_SOFT_FG_DRIVE_OFF=1` asked the presenter to bypass frame generation while the player is on the
/// driving controls (raw low-latency frames instead of interpolated ones). Parsed once; default off, so the normal
/// 2x Motion path is never touched unless the user opts in.
static DRIVE_OFF: AtomicU32 = AtomicU32::new(u32::MAX);

fn drive_off_requested() -> bool {
    let cur = DRIVE_OFF.load(Ordering::Relaxed);
    if cur != u32::MAX {
        return cur != 0;
    }
    let on = std::env::var("SANGRIAVI_SOFT_FG_DRIVE_OFF")
        .ok()
        .is_some_and(|v| matches!(v.trim(), "1" | "on" | "ON" | "true"));
    DRIVE_OFF.store(u32::from(on), Ordering::Relaxed);
    if on {
        tracing::info!("Soft FG drive bypass enabled (SANGRIAVI_SOFT_FG_DRIVE_OFF=1): raw frames while driving");
    }
    on
}

/// True when frame generation should be skipped for this frame: the opt-in drive bypass is on AND the player is on
/// the driving controls right now. False (never bypass) unless both hold, so the default path is untouched.
pub(crate) fn drive_bypass_active() -> bool {
    drive_off_requested() && crate::PLAYER_DRIVING.load(Ordering::Relaxed)
}

/// Frames shown per rendered frame for F3 HUD / FPS line / window title.
pub(crate) fn shown_per_frame() -> Option<u32> {
    // While the opt-in drive bypass is showing raw frames, the true rate is the native one (no 2x).
    if drive_bypass_active() {
        return None;
    }
    (active() && RUNNING.load(Ordering::Relaxed)).then_some(2)
}

const SOURCE: &str = r#"
#define RS "RootConstants(num32BitConstants=9, b0, visibility=SHADER_VISIBILITY_PIXEL), DescriptorTable(SRV(t0, numDescriptors=4), visibility=SHADER_VISIBILITY_PIXEL), StaticSampler(s0, filter=FILTER_MIN_MAG_MIP_LINEAR, addressU=TEXTURE_ADDRESS_CLAMP, addressV=TEXTURE_ADDRESS_CLAMP)"
cbuffer Params : register(b0) {
    float2 mvScale;
    float2 uvScale;
    float2 mvTexel;
    float  hasMv;
    float  hasOver;
    float  mvSign;
};
Texture2D<float4> prevTex : register(t0);
Texture2D<float4> currTex : register(t1);
Texture2D<float2> mvTex   : register(t2);
Texture2D<float4> overTex : register(t3);
SamplerState lin : register(s0);

struct V {
    float4 pos : SV_Position;
    float2 uv  : TEXCOORD0;
};

[RootSignature(RS)]
V vs(uint id : SV_VertexID) {
    V v;
    v.uv  = float2((id << 1) & 2, id & 2);
    v.pos = float4(v.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    return v;
}

float luma(float3 c) {
    return dot(c, float3(0.299, 0.587, 0.114));
}

float max_diff(float3 a, float3 b) {
    float3 d = abs(a - b);
    return max(d.r, max(d.g, d.b));
}

float clean1(float x) {
    return (asuint(x) & 0x7FFFFFFFu) > 0x7F800000u ? 1.0 : saturate(x);
}

float3 clean(float3 x) {
    return float3(clean1(x.r), clean1(x.g), clean1(x.b));
}

float2 sanitize_mv(float2 raw) {
    float2 mv = raw * mvScale * mvSign;
    if (!all(isfinite(mv))) return float2(0.0, 0.0);
    return mv;
}

// Smooth C-infinity displacement cap (NO hard if-cutoff -> mathematically zero center oval).
float2 half_warp(float2 mv) {
    float mag = length(mv);
    if (mag < 1e-6) return float2(0.0, 0.0);
    float capped = mag / (1.0 + mag / 0.028);
    return mv * (0.5 * capped / mag);
}

float3 apply_overlay(float3 sceneRgb, float2 uv) {
    float3 s = clean(sceneRgb);
    if (hasOver < 0.5) return s;
    float4 o = overTex.SampleLevel(lin, uv, 0);
    return clean(o.rgb + s * (1.0 - clean1(o.a)));
}

// Mode 2: Ultra-fast 5-tap clamped blend on HUD-less 3D scene + crisp overlay composite.
[RootSignature(RS)]
float4 ps_fast(V v) : SV_Target {
    float w, h;
    currTex.GetDimensions(w, h);
    float2 t = 1.0 / max(float2(w, h), float2(1.0, 1.0));

    float3 c = currTex.SampleLevel(lin, v.uv, 0).rgb;
    float3 p = prevTex.SampleLevel(lin, v.uv, 0).rgb;

    float3 cl = currTex.SampleLevel(lin, v.uv + float2(-t.x, 0.0), 0).rgb;
    float3 cr = currTex.SampleLevel(lin, v.uv + float2( t.x, 0.0), 0).rgb;
    float3 cu = currTex.SampleLevel(lin, v.uv + float2(0.0, -t.y), 0).rgb;
    float3 cd = currTex.SampleLevel(lin, v.uv + float2(0.0,  t.y), 0).rgb;

    float3 lo = min(c, min(min(cl, cr), min(cu, cd)));
    float3 hi = max(c, max(max(cl, cr), max(cu, cd)));
    float3 pClamped = clamp(p, lo, hi);

    float rgbDiff = max_diff(p, c);
    float boxSpan = luma(hi - lo);
    float weight = saturate(1.0 - rgbDiff * 5.0) * saturate(1.0 - boxSpan * 2.5);
    float3 mid3d = lerp(c, 0.5 * (pClamped + c), weight);
    return float4(apply_overlay(mid3d, v.uv), 1.0);
}

// Mode 1: HUD-Less 9-tap foreground-dilated RAGE-MV bidirectional midpoint synthesis.
// RAGE writes mv = (prev_uv - curr_uv) in pixels (verified by fsr.rs / dlss.rs with +1.0 sign).
// At midpoint F_{N-0.5}: prev is sampled at (uv + 0.5*mv) and curr at (uv - 0.5*mv), placing
// moving geometry genuinely halfway forward between F_{N-1} and F_N, while `overTex` (subtitles,
// minimap, prompts) is composited completely unwarped and razor-sharp on top!
[RootSignature(RS)]
float4 ps_motion(V v) : SV_Target {
    float3 p0 = prevTex.SampleLevel(lin, v.uv, 0).rgb;
    float3 c0 = currTex.SampleLevel(lin, v.uv, 0).rgb;

    if (hasMv < 0.5) {
        return float4(apply_overlay(c0, v.uv), 1.0);
    }

    float2 minUv = 0.5 * mvTexel;
    float2 maxUv = max(uvScale - minUv, minUv);
    float2 mvUv = clamp(v.uv * uvScale, minUv, maxUv);

    // 9-tap foreground motion dilation (center + +/-1 and +/-2 MV texels) so moving silhouettes
    // warp cleanly at full output resolution without tearing.
    float2 mv = sanitize_mv(mvTex.SampleLevel(lin, mvUv, 0));
    float best = dot(mv, mv);

    float2 offs[8] = {
        float2(-1.0,  0.0), float2( 1.0,  0.0), float2( 0.0, -1.0), float2( 0.0,  1.0),
        float2(-2.0,  0.0), float2( 2.0,  0.0), float2( 0.0, -2.0), float2( 0.0,  2.0)
    };
    [unroll]
    for (int i = 0; i < 8; i++) {
        float2 cand = sanitize_mv(mvTex.SampleLevel(lin, clamp(mvUv + offs[i] * mvTexel, minUv, maxUv), 0));
        float d2 = dot(cand, cand);
        if (d2 > best) {
            best = d2;
            mv = cand;
        }
    }

    float2 vh = half_warp(mv);
    float2 uvPrev = saturate(v.uv + vh);
    float2 uvCurr = saturate(v.uv - vh);

    float3 pw = prevTex.SampleLevel(lin, uvPrev, 0).rgb;
    float3 cw = currTex.SampleLevel(lin, uvCurr, 0).rgb;

    float errW = max_diff(pw, cw);
    float conf = smoothstep(0.20, 0.04, errW);
    // Fast-turn anti-smear guard (inspired by FG_TURN_RESET): smoothly attenuate warp during rapid
    // camera whips (>23 px/frame) back to the crisp real frame so fast turns never melt or ghost.
    float mvMag = sqrt(best);
    conf *= smoothstep(0.060, 0.018, mvMag);
    float2 inBounds = step(float2(0.001, 0.001), v.uv + vh) * step(v.uv + vh, float2(0.999, 0.999))
                    * step(float2(0.001, 0.001), v.uv - vh) * step(v.uv - vh, float2(0.999, 0.999));
    conf *= inBounds.x * inBounds.y;

    float3 mid3d = lerp(c0, 0.5 * (pw + cw), conf);
    return float4(apply_overlay(mid3d, v.uv), 1.0);
}
"#;

fn compile(entry: PCSTR, target: PCSTR) -> windows::core::Result<ID3DBlob> {
    let mut code: Option<ID3DBlob> = None;
    // SAFETY: static HLSL source and entry/target names live through the call.
    unsafe {
        D3DCompile(
            SOURCE.as_ptr().cast(),
            SOURCE.len(),
            s!("soft_fg"),
            None,
            None,
            entry,
            target,
            0,
            0,
            &mut code,
            None,
        )?;
    }
    code.ok_or_else(windows::core::Error::empty)
}

fn make_history_texture(
    device: &ID3D12Device,
    width: u32,
    height: u32,
    format: DXGI_FORMAT,
    initial: D3D12_RESOURCE_STATES,
) -> windows::core::Result<ID3D12Resource> {
    let heap = D3D12_HEAP_PROPERTIES {
        Type: D3D12_HEAP_TYPE_DEFAULT,
        ..Default::default()
    };
    let desc = D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
        Width: u64::from(width),
        Height: height,
        DepthOrArraySize: 1,
        MipLevels: 1,
        Format: format,
        SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
        Flags: D3D12_RESOURCE_FLAG_NONE,
        ..Default::default()
    };
    let mut res: Option<ID3D12Resource> = None;
    // SAFETY: plain committed Texture2D creation.
    unsafe {
        device.CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, initial, None, &mut res)?;
    }
    res.ok_or_else(windows::core::Error::empty)
}

/// Deferred swapchain `Present` job executed `dt/2` AFTER `mid_fence` completes on the GPU.
struct PendingPresent {
    swap_chain: IDXGISwapChain3,
    tearing: bool,
    fence: Option<(ID3D12Fence, u64)>,
    /// Set once `fence` completes on GPU.
    due: Option<Instant>,
}
// SAFETY: DXGI swap chain and D3D12 fence COM calls are serialized by `PacerState`'s mutex.
unsafe impl Send for PendingPresent {}

struct PacerState {
    pending: Option<PendingPresent>,
    stop: bool,
}

fn present_once(sc: &IDXGISwapChain3, tearing: bool) {
    // SAFETY: live swap chain, serialized under PacerState mutex.
    unsafe {
        if tearing {
            if sc.Present(0, DXGI_PRESENT_ALLOW_TEARING).is_err() {
                let _ = sc.Present(0, DXGI_PRESENT(0));
            }
        } else {
            let _ = sc.Present(0, DXGI_PRESENT(0));
        }
    }
}

struct EventHandle(HANDLE);
// SAFETY: Win32 event handle signaled/waited across threads.
unsafe impl Send for EventHandle {}
unsafe impl Sync for EventHandle {}
impl Drop for EventHandle {
    fn drop(&mut self) {
        if !self.0.is_invalid() {
            // SAFETY: owned event handle.
            unsafe {
                let _ = CloseHandle(self.0);
            }
        }
    }
}

struct Pacer {
    shared: Arc<(Mutex<PacerState>, Condvar)>,
    wake_event: Arc<EventHandle>,
    thread: Option<std::thread::JoinHandle<()>>,
}

impl Pacer {
    fn new() -> Self {
        let shared = Arc::new((
            Mutex::new(PacerState {
                pending: None,
                stop: false,
            }),
            Condvar::new(),
        ));
        let event = unsafe { CreateEventW(None, false, false, None) }.unwrap_or_default();
        let wake_event = Arc::new(EventHandle(event));
        let worker_shared = Arc::clone(&shared);
        let worker_event = Arc::clone(&wake_event);
        let thread = std::thread::Builder::new()
            .name("sangriavi-softfg-pacer".into())
            .spawn(move || {
                const TIMER_ALL_ACCESS: u32 = 0x1F0003;
                let hi_timer = unsafe {
                    CreateWaitableTimerExW(
                        None,
                        windows::core::PCWSTR::null(),
                        CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
                        TIMER_ALL_ACCESS,
                    )
                }
                .ok()
                .map(EventHandle);
                let (lock, cv) = &*worker_shared;
                let mut st = lock.lock().unwrap_or_else(|e| e.into_inner());
                let mut last_gpu_done: Option<Instant> = None;
                let mut gpu_ema_ms: f64 = 0.0;
                let mut recent_dt: [f64; 3] = [0.0; 3];
                let mut recent_n: usize = 0;
                let mut paced_count: u64 = 0;
                loop {
                    if st.stop {
                        break;
                    }
                    let Some(job) = st.pending.as_mut() else {
                        st = cv.wait(st).unwrap_or_else(|e| e.into_inner());
                        continue;
                    };
                    // Phase 1: Wait for F_{N-0.5}'s GPU fence WITHOUT holding `lock` so
                    // main thread never stalls; measure true GPU-to-GPU interval on completion!
                    if job.due.is_none() {
                        if let Some((fence, val)) = job.fence.take()
                            && val > 0
                        {
                            let done = unsafe { fence.GetCompletedValue() } >= val;
                            if !done && !worker_event.0.is_invalid() {
                                let armed = unsafe { fence.SetEventOnCompletion(val, worker_event.0) }.is_ok();
                                drop(st);
                                if armed {
                                    unsafe { WaitForSingleObject(worker_event.0, 450) };
                                }
                                st = lock.lock().unwrap_or_else(|e| e.into_inner());
                                if st.stop {
                                    break;
                                }
                            }
                        }
                        let gpu_now = Instant::now();
                        let mut target_dt = gpu_ema_ms;
                        if let Some(prev_gpu) = last_gpu_done {
                            let dt_ms = gpu_now.duration_since(prev_gpu).as_secs_f64() * 1000.0;
                            let clamped = dt_ms.clamp(8.0, 500.0);
                            recent_dt[recent_n % 3] = clamped;
                            recent_n = recent_n.saturating_add(1);
                            let med_dt = if recent_n >= 3 {
                                let mut s = recent_dt;
                                s.sort_by(|a, b| a.total_cmp(b));
                                s[1]
                            } else {
                                clamped
                            };
                            if gpu_ema_ms <= 0.0 {
                                gpu_ema_ms = med_dt;
                            } else {
                                gpu_ema_ms = gpu_ema_ms * 0.70 + med_dt * 0.30;
                            }
                            target_dt = gpu_ema_ms.min(med_dt * 1.08);
                        }
                        last_gpu_done = Some(gpu_now);
                        let half_ms = (target_dt * 0.47).clamp(6.0, 180.0);
                        if let Some(job) = st.pending.as_mut() {
                            job.due = Some(gpu_now + Duration::from_secs_f64(half_ms / 1000.0));
                        }
                        continue;
                    }
                    // Phase 2: Sub-ms high-resolution waitable timer + short spin tail (~±0.2 ms jitter
                    // instead of ±15 ms Windows Condvar jitter), waking immediately on flush/stop!
                    let due = job.due.unwrap_or_else(Instant::now);
                    let now = Instant::now();
                    if now < due {
                        let rem = due - now;
                        if let Some(ref th) = hi_timer
                            && !worker_event.0.is_invalid()
                        {
                            drop(st);
                            let mut woken_early = false;
                            if rem > Duration::from_micros(500) {
                                let coarse = rem - Duration::from_micros(400);
                                let due_100ns: i64 = -((coarse.as_nanos() / 100).max(1) as i64);
                                let armed = unsafe {
                                    SetWaitableTimerEx(th.0, &due_100ns, 0, None, None, None, 0)
                                }
                                .is_ok();
                                if armed {
                                    let handles = [worker_event.0, th.0];
                                    let res = unsafe { WaitForMultipleObjects(&handles, false, 300) };
                                    // WAIT_OBJECT_0 (0) means `wake_event` was signaled by flush/stop.
                                    woken_early = res.0 == 0;
                                }
                            }
                            if !woken_early {
                                while Instant::now() < due {
                                    std::hint::spin_loop();
                                }
                            }
                            st = lock.lock().unwrap_or_else(|e| e.into_inner());
                            continue;
                        }
                        let (guard, _) = cv
                            .wait_timeout(st, rem)
                            .unwrap_or_else(|e| e.into_inner());
                        st = guard;
                        continue;
                    }
                    if let Some(job) = st.pending.take() {
                        present_once(&job.swap_chain, job.tearing);
                        paced_count += 1;
                        if paced_count == 1 || paced_count == 30 || paced_count.is_multiple_of(120) {
                            tracing::info!(
                                paced_frames = paced_count,
                                gpu_ema_ms = format_args!("{:.1}", gpu_ema_ms),
                                half_ms = format_args!("{:.1}", (gpu_ema_ms * 0.48).clamp(8.0, 200.0)),
                                "universal FL 11_0 Soft FG pacer cadence (true GPU-to-GPU dt/2)"
                            );
                        }
                        cv.notify_all();
                    }
                }
            })
            .ok();
        Self {
            shared,
            wake_event,
            thread,
        }
    }

    /// Schedules the already-submitted real frame `Present` at `dt/2` AFTER `mid_fence` finishes on GPU.
    fn schedule(
        &self,
        swap_chain: IDXGISwapChain3,
        tearing: bool,
        mid_fence: Option<(ID3D12Fence, u64)>,
    ) {
        let (lock, cv) = &*self.shared;
        let mut st = lock.lock().unwrap_or_else(|e| e.into_inner());
        if let Some(prev) = st.pending.take() {
            present_once(&prev.swap_chain, prev.tearing);
        }
        st.pending = Some(PendingPresent {
            swap_chain,
            tearing,
            fence: mid_fence,
            due: None,
        });
        if !self.wake_event.0.is_invalid() {
            unsafe {
                let _ = SetEvent(self.wake_event.0);
            }
        }
        cv.notify_one();
    }

    /// Waits cleanly (up to `max_wait`) for the pacer thread to present the pending `F_N` at its
    /// exact `t_gpu + dt/2` target before Frame N+1 touches the swapchain; flushes immediately if
    /// `max_wait` expires. Costs 0 ms of GPU throughput since Frame N+1's 3D work is already queued.
    fn wait_for_pending(&self, max_wait: Duration) {
        let (lock, cv) = &*self.shared;
        let deadline = Instant::now() + max_wait;
        let mut st = lock.lock().unwrap_or_else(|e| e.into_inner());
        while st.pending.is_some() {
            let now = Instant::now();
            if now >= deadline {
                if let Some(job) = st.pending.take() {
                    present_once(&job.swap_chain, job.tearing);
                }
                break;
            }
            let (guard, _) = cv
                .wait_timeout(st, deadline - now)
                .unwrap_or_else(|e| e.into_inner());
            st = guard;
        }
    }

    /// Immediately presents any pending deferred frame (used on `ResizeBuffers` / shutdown).
    fn flush(&self) {
        let (lock, cv) = &*self.shared;
        let mut st = lock.lock().unwrap_or_else(|e| e.into_inner());
        if let Some(job) = st.pending.take() {
            present_once(&job.swap_chain, job.tearing);
        }
        if !self.wake_event.0.is_invalid() {
            unsafe {
                let _ = SetEvent(self.wake_event.0);
            }
        }
        cv.notify_all();
    }
}

impl Drop for Pacer {
    fn drop(&mut self) {
        let (lock, cv) = &*self.shared;
        {
            let mut st = lock.lock().unwrap_or_else(|e| e.into_inner());
            if let Some(job) = st.pending.take() {
                present_once(&job.swap_chain, job.tearing);
            }
            st.stop = true;
            if !self.wake_event.0.is_invalid() {
                unsafe {
                    let _ = SetEvent(self.wake_event.0);
                }
            }
            cv.notify_all();
        }
        if let Some(t) = self.thread.take() {
            let _ = t.join();
        }
    }
}

/// Per-presenter FL 11_0 2x Frame Generator state.
pub(crate) struct SoftFg {
    root: ID3D12RootSignature,
    pso_motion: ID3D12PipelineState,
    pso_fast: ID3D12PipelineState,
    views: Vec<ID3D12DescriptorHeap>,
    step: u32,
    pub(crate) prev: ID3D12Resource,
    pub(crate) curr: ID3D12Resource,
    pub(crate) prev_state: D3D12_RESOURCE_STATES,
    pub(crate) curr_state: D3D12_RESOURCE_STATES,
    pub(crate) has_prev: bool,
    pub(crate) width: u32,
    pub(crate) height: u32,
    pub(crate) scene_format: DXGI_FORMAT,
    pub(crate) rt_format: DXGI_FORMAT,
    pacer: Pacer,
}

// SAFETY: D3D12 objects are free-threaded; accessed only under Presenter's mutex.
unsafe impl Send for SoftFg {}

impl SoftFg {
    pub(crate) fn new(
        host: &Host,
        width: u32,
        height: u32,
        scene_format: DXGI_FORMAT,
        rt_format: DXGI_FORMAT,
    ) -> windows::core::Result<Self> {
        let (vs, ps_m, ps_f) = (
            compile(s!("vs"), s!("vs_5_1"))?,
            compile(s!("ps_motion"), s!("ps_5_1"))?,
            compile(s!("ps_fast"), s!("ps_5_1"))?,
        );
        // SAFETY: compiled blobs live through pipeline creation.
        unsafe {
            let bytes = |b: &ID3DBlob| {
                std::slice::from_raw_parts(b.GetBufferPointer().cast::<u8>(), b.GetBufferSize())
            };
            let code = |b: &ID3DBlob| D3D12_SHADER_BYTECODE {
                pShaderBytecode: b.GetBufferPointer(),
                BytecodeLength: b.GetBufferSize(),
            };
            let device = &host.device;
            let root: ID3D12RootSignature = device.CreateRootSignature(0, bytes(&vs))?;
            let make_pso = |ps: &ID3DBlob| -> windows::core::Result<ID3D12PipelineState> {
                let mut desc = D3D12_GRAPHICS_PIPELINE_STATE_DESC {
                    pRootSignature: std::mem::transmute_copy(&root),
                    VS: code(&vs),
                    PS: code(ps),
                    SampleMask: u32::MAX,
                    RasterizerState: D3D12_RASTERIZER_DESC {
                        FillMode: D3D12_FILL_MODE_SOLID,
                        CullMode: D3D12_CULL_MODE_NONE,
                        ..Default::default()
                    },
                    PrimitiveTopologyType: D3D12_PRIMITIVE_TOPOLOGY_TYPE_TRIANGLE,
                    NumRenderTargets: 1,
                    SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
                    ..Default::default()
                };
                desc.RTVFormats[0] = rt_format;
                desc.BlendState.RenderTarget[0].RenderTargetWriteMask =
                    D3D12_COLOR_WRITE_ENABLE_ALL.0 as u8;
                device.CreateGraphicsPipelineState(&desc)
            };
            let pso_motion = make_pso(&ps_m)?;
            let pso_fast = make_pso(&ps_f)?;
            let prev = make_history_texture(device, width, height, scene_format, D3D12_RESOURCE_STATE_COPY_DEST)?;
            let curr = make_history_texture(device, width, height, scene_format, D3D12_RESOURCE_STATE_COPY_DEST)?;
            let step = device.GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
            tracing::info!(
                width,
                height,
                scene_format = scene_format.0,
                rt_format = rt_format.0,
                vram_mb = (u64::from(width) * u64::from(height) * 8) >> 20,
                "universal FL 11_0 2x frame generator ready (v6.1 HUD-less RAGE-MV bidirectional warp + crisp planes[1] composite)"
            );
            Ok(SoftFg {
                root,
                pso_motion,
                pso_fast,
                views: Vec::new(),
                step,
                prev,
                curr,
                prev_state: D3D12_RESOURCE_STATE_COPY_DEST,
                curr_state: D3D12_RESOURCE_STATE_COPY_DEST,
                has_prev: false,
                width,
                height,
                scene_format,
                rt_format,
                pacer: Pacer::new(),
            })
        }
    }

    pub(crate) fn matches(
        &self,
        width: u32,
        height: u32,
        scene_format: DXGI_FORMAT,
        rt_format: DXGI_FORMAT,
    ) -> bool {
        self.width == width
            && self.height == height
            && self.scene_format == scene_format
            && self.rt_format == rt_format
    }

    /// Waits cleanly for the pacer thread to flip `F_N` at `t_gpu + dt/2` before Frame N+1 presents.
    pub(crate) fn wait_pending(&self) {
        self.pacer.wait_for_pending(Duration::from_millis(220));
    }

    /// Immediately flushes any pending deferred Present (used on `ResizeBuffers`).
    pub(crate) fn flush_pending(&self) {
        self.pacer.flush();
    }

    /// Schedules the deferred real-frame Present `~dt/2` AFTER `mid_fence` finishes on GPU.
    pub(crate) fn schedule_real_present(
        &mut self,
        swap_chain: &IDXGISwapChain3,
        tearing: bool,
        mid_fence: Option<(ID3D12Fence, u64)>,
    ) {
        self.pacer.schedule(swap_chain.clone(), tearing, mid_fence);
    }

    /// Transitions `curr` to `target_state` on `list` if needed.
    pub(crate) fn transition_curr(
        &mut self,
        list: &ID3D12GraphicsCommandList,
        target_state: D3D12_RESOURCE_STATES,
    ) {
        if self.curr_state != target_state {
            // SAFETY: open command list and live `curr` texture.
            unsafe {
                list.ResourceBarrier(&[transition(&self.curr, self.curr_state, target_state)]);
            }
            self.curr_state = target_state;
        }
    }

    /// Records the HUD-less midpoint interpolation draw from `(prev, curr, mv)` into `back`
    /// (`RENDER_TARGET` state), compositing `overlay` (`planes[1]`, already in `PIXEL_SHADER_RESOURCE`)
    /// razor-sharp on top.
    ///
    /// Returns `Ok(true)` if an interpolated frame `F_{N-0.5}` was drawn, or `Ok(false)` if
    /// skipped (e.g., Mode 1 on a 2D menu / loading screen / cut with no fresh RAGE motion vectors:
    /// never fake-doubles!).
    #[allow(clippy::too_many_arguments)]
    pub(crate) fn record_interpolate(
        &mut self,
        host: &Host,
        slot: usize,
        copy_list: &crate::host::HostList,
        back: &ID3D12Resource,
        ((left, top), (vp_w, vp_h)): ((u32, u32), (u32, u32)),
        overlay: Option<(&ID3D12Resource, DXGI_FORMAT)>,
        fg_mode: u32,
    ) -> windows::core::Result<bool> {
        static MV_SIGN: std::sync::OnceLock<f32> = std::sync::OnceLock::new();
        let mv_sign = *MV_SIGN.get_or_init(|| {
            std::env::var("SANGRIAVI_SOFT_FG_MV_SIGN")
                .ok()
                .and_then(|v| v.trim().parse::<f32>().ok())
                .filter(|v| v.is_finite() && *v != 0.0)
                .unwrap_or(1.0)
        });
        let mv_info = if fg_mode == 1 {
            crate::fg::inputs_for_present().and_then(|inp| {
                if !inp.fresh || inp.reset {
                    return None;
                }
                let (tex, state_bits) = inp.motion;
                // SAFETY: live host resource.
                let desc = unsafe { tex.GetDesc() };
                let fmt = desc.Format;
                // Accept only floating-point 2/4-channel motion vector formats.
                if !matches!(fmt.0, 34 | 16 | 10 | 2) || desc.Width == 0 || desc.Height == 0 {
                    return None;
                }
                let tex_w = desc.Width as f32;
                let tex_h = desc.Height as f32;
                let ren_w = (inp.render[0].max(1) as f32).min(tex_w);
                let ren_h = (inp.render[1].max(1) as f32).min(tex_h);
                let mv_scale = [inp.mv_pixels[0] / ren_w, inp.mv_pixels[1] / ren_h];
                let uv_scale = [ren_w / tex_w, ren_h / tex_h];
                let mv_texel = [1.0 / tex_w, 1.0 / tex_h];
                static LOGGED_MV: std::sync::Once = std::sync::Once::new();
                LOGGED_MV.call_once(|| {
                    tracing::info!(
                        mv_size = ?(desc.Width, desc.Height),
                        render = ?inp.render,
                        mv_fmt = fmt.0,
                        ?mv_scale,
                        ?uv_scale,
                        mv_sign,
                        hudless = overlay.is_some(),
                        "universal FL 11_0 Soft FG v6.1: RAGE motion vectors bound (HUD-less bidirectional midpoint warp active)"
                    );
                });
                Some((tex, D3D12_RESOURCE_STATES(state_bits as i32), fmt, mv_scale, uv_scale, mv_texel))
            })
        } else {
            None
        };

        // Honest FG: in Mode 1 (RAGE-MV), if this frame has no fresh motion vectors
        // (2D menu, loading screen, camera cut), do NOT warp or fake-double it.
        if fg_mode == 1 && mv_info.is_none() {
            RUNNING.store(false, Ordering::Relaxed);
            return Ok(false);
        }

        while self.views.len() <= slot {
            // SAFETY: plain shader-visible descriptor heap creation (t0=prev, t1=curr, t2=mv, t3=over).
            let heap = unsafe {
                host.device.CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                    Type: D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,
                    NumDescriptors: 4,
                    Flags: D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,
                    NodeMask: 0,
                })?
            };
            self.views.push(heap);
        }
        let list = &copy_list.list;
        let views = &self.views[slot];
        let has_over = if overlay.is_some() { 1.0f32 } else { 0.0f32 };
        let params: [f32; 9] = if let Some((_, _, _, mv_scale, uv_scale, mv_texel)) = &mv_info {
            [
                mv_scale[0],
                mv_scale[1],
                uv_scale[0],
                uv_scale[1],
                mv_texel[0],
                mv_texel[1],
                1.0,
                has_over,
                mv_sign,
            ]
        } else {
            [0.0, 0.0, 1.0, 1.0, 1.0, 1.0, 0.0, has_over, mv_sign]
        };

        // SAFETY: open list, live resources in PIXEL_SHADER_RESOURCE and RENDER_TARGET states.
        unsafe {
            let (cpu, gpu) = (
                views.GetCPUDescriptorHandleForHeapStart(),
                views.GetGPUDescriptorHandleForHeapStart(),
            );
            let write_srv = |idx: usize, res: &ID3D12Resource, fmt: DXGI_FORMAT| {
                let at = D3D12_CPU_DESCRIPTOR_HANDLE {
                    ptr: cpu.ptr + (idx * self.step as usize),
                };
                let desc = D3D12_SHADER_RESOURCE_VIEW_DESC {
                    Format: fmt,
                    ViewDimension: D3D12_SRV_DIMENSION_TEXTURE2D,
                    Shader4ComponentMapping: D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
                    Anonymous: D3D12_SHADER_RESOURCE_VIEW_DESC_0 {
                        Texture2D: D3D12_TEX2D_SRV {
                            MipLevels: 1,
                            ..Default::default()
                        },
                    },
                };
                host.device.CreateShaderResourceView(Some(res), Some(&desc), at);
            };
            write_srv(0, &self.prev, self.scene_format);
            write_srv(1, &self.curr, self.scene_format);
            if let Some((ref tex, _, fmt, ..)) = mv_info {
                copy_list.keep(tex);
                write_srv(2, tex, fmt);
            } else {
                write_srv(2, &self.curr, self.scene_format);
            }
            if let Some((over_tex, over_fmt)) = overlay {
                write_srv(3, over_tex, over_fmt);
            } else {
                write_srv(3, &self.curr, self.scene_format);
            }

            if let Some((ref tex, orig_state, ..)) = mv_info
                && orig_state != D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE
            {
                list.ResourceBarrier(&[transition(
                    tex,
                    orig_state,
                    D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,
                )]);
            }

            let rtv = host.rtv(Some(back), None);
            list.OMSetRenderTargets(1, Some(&rtv), false, None);
            list.SetDescriptorHeaps(&[Some(views.clone())]);
            list.SetGraphicsRootSignature(&self.root);
            list.SetPipelineState(if fg_mode == 2 { &self.pso_fast } else { &self.pso_motion });
            list.SetGraphicsRoot32BitConstants(0, 9, params.as_ptr().cast(), 0);
            list.SetGraphicsRootDescriptorTable(1, gpu);
            list.IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
            list.RSSetViewports(&[D3D12_VIEWPORT {
                TopLeftX: left as f32,
                TopLeftY: top as f32,
                Width: vp_w as f32,
                Height: vp_h as f32,
                MaxDepth: 1.0,
                ..Default::default()
            }]);
            list.RSSetScissorRects(&[RECT {
                left: left as i32,
                top: top as i32,
                right: (left + vp_w) as i32,
                bottom: (top + vp_h) as i32,
            }]);
            list.DrawInstanced(3, 1, 0, 0);

            if let Some((ref tex, orig_state, ..)) = mv_info
                && orig_state != D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE
            {
                list.ResourceBarrier(&[transition(
                    tex,
                    D3D12_RESOURCE_STATE_PIXEL_SHADER_RESOURCE,
                    orig_state,
                )]);
            }
        }
        RUNNING.store(true, Ordering::Relaxed);
        Ok(true)
    }

    /// Swaps `curr` into `prev` in O(1) without any GPU copy.
    pub(crate) fn advance_history(&mut self) {
        std::mem::swap(&mut self.prev, &mut self.curr);
        std::mem::swap(&mut self.prev_state, &mut self.curr_state);
        self.has_prev = true;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_soft_fg_modes() {
        assert_eq!(parse_mode(None), 0);
        assert_eq!(parse_mode(Some("")), 0);
        assert_eq!(parse_mode(Some("0")), 0);
        assert_eq!(parse_mode(Some("1")), 1);
        assert_eq!(parse_mode(Some("2")), 2);
        assert_eq!(parse_mode(Some("motion")), 1);
        assert_eq!(parse_mode(Some("fast")), 2);
    }

    #[test]
    fn shaders_compile_sm51() {
        assert!(compile(s!("vs"), s!("vs_5_1")).is_ok());
        assert!(compile(s!("ps_motion"), s!("ps_5_1")).is_ok());
        assert!(compile(s!("ps_fast"), s!("ps_5_1")).is_ok());
    }
}
