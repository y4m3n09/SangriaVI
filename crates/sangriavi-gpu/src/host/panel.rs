//! Diagnostics: the run's numbers on the picture (`SANGRIAVI_PANEL=1`; off by
//! default; F3 shows and hides it while our window has the focus): white
//! text on a black box in the upper left corner of what is shown, so that a
//! screenshot carries them, with what it costs itself on the submitting
//! thread. Made again twice a second from the counters of
//! the frame-rate line, memory and textures; a frame itself only copies the
//! box out of a buffer in the card's memory. Copied onto the swap chain's
//! buffer, behind the title's picture: saved frames and the frame recorder
//! see the title's own.

use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::{Duration, Instant};

use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{GetAsyncKeyState, VK_F3};
use windows_sys::Win32::UI::WindowsAndMessaging::{GetForegroundWindow, GetWindowThreadProcessId};

use super::font::{colours, glyph};
use super::{Host, HostList, transition};

/// How often the numbers change.
const EVERY: Duration = Duration::from_millis(500);

/// VODKA-style Scale2x canvas dimensions (at 1x = 288x296 px, ultra-crisp on 720p/1080p).
const BASE_W: u32 = 288;
const BASE_H: u32 = 296;
const PAD: u32 = 10;
const CHAR_W: u32 = 11; // 10px Scale2x glyph + 1px spacing
const LINE_H: u32 = 20; // 18px Scale2x glyph + 2px spacing

/// The texts are put into one of these in turn: the card reads the others,
/// at most half a second old.
const UPLOADS: usize = 4;

fn asked() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| crate::switch::on("SANGRIAVI_PANEL"))
}

/// Whether it is shown now.
pub(super) fn shown() -> &'static AtomicBool {
    static SHOWN: OnceLock<AtomicBool> = OnceLock::new();
    SHOWN.get_or_init(|| AtomicBool::new(asked()))
}

/// F3 was pressed since the last call, with one of our windows in front.
fn pressed() -> bool {
    static DOWN: AtomicBool = AtomicBool::new(false);
    // SAFETY: a plain query.
    let down = unsafe { GetAsyncKeyState(i32::from(VK_F3)) } < 0;
    if DOWN.swap(down, Ordering::Relaxed) || !down {
        return false;
    }
    let mut process = 0;
    // SAFETY: plain queries; room for the answer.
    unsafe { GetWindowThreadProcessId(GetForegroundWindow(), &mut process) };
    process == std::process::id()
}

/// The box's size in pixels.
const fn size(scale: u32) -> (u32, u32) {
    (BASE_W * scale, BASE_H * scale)
}

/// 1x at 720p/1080p (razor-sharp native Scale2x 10x18), 2x at 4K.
fn scale(height: u32) -> u32 {
    (height / 1440).max(1)
}

/// SangriaVI: how many lines of a picture `height` lines high the box takes
/// while it is shown (0 while hidden), for what stands below it (the
/// trainer menu, `super::trainer`).
pub(super) fn lines_taken(height: u32) -> u32 {
    if shown().load(Ordering::Relaxed) { size(scale(height)).1 } else { 0 }
}

/// Helper to blit a VODKA Scale2x string onto a 4-byte pixel buffer at (x0, y0) with multiplier `m` (1 or 2).
fn draw_str(
    buf: &mut [u8],
    pitch: usize,
    w: u32,
    h: u32,
    scale: u32,
    x0: u32,
    y0: u32,
    text: &str,
    col: [u8; 4],
    m: u32,
) {
    let mut cx = x0;
    for ch in text.chars() {
        let g = super::vodka_font::glyph(ch);
        for (gy, row) in g.iter().enumerate() {
            for (gx, &on) in row.iter().enumerate() {
                if !on {
                    continue;
                }
                for dy in 0..(m * scale) {
                    let py = (y0 + gy as u32 * m) * scale + dy;
                    if py >= h { continue; }
                    for dx in 0..(m * scale) {
                        let px = (cx + gx as u32 * m) * scale + dx;
                        if px >= w { continue; }
                        let at = py as usize * pitch + px as usize * 4;
                        if at + 4 <= buf.len() {
                            buf[at..at + 4].copy_from_slice(&col);
                        }
                    }
                }
            }
        }
        cx += CHAR_W * m;
    }
}

/// Helper to fill a rectangle in base coordinates onto the scaled 4-byte buffer.
fn fill_rect(buf: &mut [u8], pitch: usize, w: u32, h: u32, scale: u32, x0: u32, y0: u32, rw: u32, rh: u32, col: [u8; 4]) {
    let x_end = ((x0 + rw) * scale).min(w);
    let y_end = ((y0 + rh) * scale).min(h);
    for py in (y0 * scale)..y_end {
        let row = py as usize * pitch;
        for px in (x0 * scale)..x_end {
            let at = row + px as usize * 4;
            if at + 4 <= buf.len() {
                buf[at..at + 4].copy_from_slice(&col);
            }
        }
    }
}

/// VODKA-style Scale2x HUD renderer with SangriaVI wine-obsidian gradient, giant 2x FPS,
/// tall vertical frametime graph, left/right aligned rows, and colored VRAM bar.
fn painted(
    lines: &[String],
    history: &[f32],
    vram_pct: f32,
    scale: u32,
    format: DXGI_FORMAT,
    colours: [&[u8]; 2],
    pitch: usize,
) -> Vec<u8> {
    let (w, h) = size(scale);
    let bytes = colours[0].len();
    let mut out = vec![0u8; pitch * h as usize];
    if bytes != 4 {
        return out;
    }
    let bgra = format.0 == 87;
    let px = |r: u8, g: u8, b: u8| -> [u8; 4] {
        if bgra { [b, g, r, 0xFF] } else { [r, g, b, 0xFF] }
    };

    // Clean matte dark-charcoal VODKA 0.8.1 card + 1px subtle Sangria crimson rim
    let c_border = px(185, 34, 72);
    for py in 0..h {
        let row = py as usize * pitch;
        for px_i in 0..w {
            let col = if px_i == 0 || py == 0 || px_i + 1 == w || py + 1 == h {
                c_border
            } else {
                px(20, 18, 22)
            };
            let at = row + px_i as usize * 4;
            out[at..at + 4].copy_from_slice(&col);
        }
    }

    let c_white  = px(255, 255, 255);
    let c_label  = px(198, 178, 188);
    let c_gold   = px(255, 198, 76);
    let c_amber  = px(255, 146, 56);
    let c_cyan   = px(110, 212, 245);
    let c_bar    = px(255, 152, 54);
    let c_spike  = px(235, 48, 92);
    let c_grid   = px(34, 18, 26);
    let c_vram_bg = px(42, 22, 32);
    let c_vram_fg = if vram_pct < 0.78 {
        px(52, 211, 153)
    } else if vram_pct < 0.94 {
        px(251, 191, 36)
    } else {
        px(239, 68, 68)
    };

    // Row 0: GIANT 2x FPS number + "fps" + right-aligned ms (exact VODKA hero header)
    if let Some(hdr) = lines.first() {
        let parts: Vec<&str> = hdr.split('|').collect();
        let fps_str = parts.first().copied().unwrap_or("0");
        let ms_str  = parts.get(1).copied().unwrap_or("0.0 ms");
        draw_str(&mut out, pitch, w, h, scale, PAD, 8, fps_str, c_white, 2);
        let after_fps = PAD + (fps_str.len() as u32) * CHAR_W * 2 + 6;
        draw_str(&mut out, pitch, w, h, scale, after_fps, 24, "fps", c_label, 1);
        let ms_x = BASE_W.saturating_sub(PAD + (ms_str.len() as u32) * CHAR_W);
        draw_str(&mut out, pitch, w, h, scale, ms_x, 12, ms_str, c_gold, 1);
        // Tiny SangriaVI brand tag under ms (shows FG 2X when Universal Frame Gen is active)
        let tag = if crate::soft_fg::shown_per_frame().is_some() {
            "FG 2X UNI"
        } else {
            "SangriaVI"
        };
        let tag_x = BASE_W.saturating_sub(PAD + (tag.len() as u32) * CHAR_W);
        let tag_col = if crate::soft_fg::shown_per_frame().is_some() { c_cyan } else { c_border };
        draw_str(&mut out, pitch, w, h, scale, tag_x, 28, tag, tag_col, 1);
    }

    // Tall VODKA frametime bar graph (y = 50..90, 40px tall, 54 vertical bars)
    let gx = PAD;
    let gy = 50u32;
    let gw = BASE_W - 2 * PAD;
    let gh = 40u32;
    fill_rect(&mut out, pitch, w, h, scale, gx, gy, gw, gh, c_grid);
    // Horizontal reference line (33.3 ms)
    fill_rect(&mut out, pitch, w, h, scale, gx, gy + gh - 13, gw, 1, px(70, 32, 48));
    let max_bars = 54usize;
    let bars = history.len().min(max_bars);
    let step = (gw / max_bars as u32).max(2);
    let bar_w = step.saturating_sub(1).max(1);
    for i in 0..bars {
        let ms = history[history.len() - bars + i];
        let norm = (ms / 100.0).clamp(0.06, 1.0);
        let bh = ((norm * gh as f32).round() as u32).min(gh);
        let bx = gx + (i as u32) * step;
        let col = if ms > 66.0 { c_spike } else { c_bar };
        fill_rect(&mut out, pitch, w, h, scale, bx, gy + gh - bh, bar_w, bh, col);
    }

    // Structured VODKA-style key/value rows (starting at y = 98)
    let mut cy = 98u32;
    for (idx, line) in lines.iter().skip(1).enumerate() {
        if line == "__VRAM_BAR__" {
            fill_rect(&mut out, pitch, w, h, scale, PAD, cy + 3, BASE_W - 2 * PAD, 7, c_vram_bg);
            let fill_w = (((BASE_W - 2 * PAD) as f32) * vram_pct.clamp(0.0, 1.0)).round() as u32;
            fill_rect(&mut out, pitch, w, h, scale, PAD, cy + 3, fill_w, 7, c_vram_fg);
            cy += 14;
            continue;
        }
        if let Some((k, v)) = line.split_once('|') {
            draw_str(&mut out, pitch, w, h, scale, PAD, cy, k, c_label, 1);
            let val_col = match idx {
                0..=2 => c_amber,
                3..=4 => c_cyan,
                5 => c_vram_fg,
                _ => c_gold,
            };
            let vx = BASE_W.saturating_sub(PAD + (v.len() as u32) * CHAR_W);
            draw_str(&mut out, pitch, w, h, scale, vx, cy, v, val_col, 1);
        } else {
            draw_str(&mut out, pitch, w, h, scale, PAD, cy, line, c_label, 1);
        }
        cy += LINE_H;
        if cy + LINE_H > BASE_H { break; }
    }
    out
}

/// The counters read for it. They grow, and go back to 0 with the frame-rate
/// line (right behind a look of ours).
#[derive(Clone, Copy, Default)]
struct Counters([u64; COUNTERS]);

const COUNTERS: usize = 12;

impl Counters {
    fn now() -> Counters {
        use super::{CARD_CLOCK_US, COPY_BACK, PREPARING};
        use crate::copystat::{C, peek};
        let get = |a: &std::sync::atomic::AtomicU64| a.load(Ordering::Relaxed);
        Counters([
            super::worked(),
            get(&CARD_CLOCK_US[0]),
            get(&CARD_CLOCK_US[1]),
            get(&CARD_CLOCK_US[2]),
            get(&PREPARING[3]),
            get(&COPY_BACK[0]),
            get(&COPY_BACK[1]),
            get(&crate::shadow::CARD_STATS[0]),
            // (Those not meant: what is left out on purpose is no fault.)
            crate::drops::totals().1,
            peek(C::RecordNs),
            crate::draw::drawn(),
            peek(C::PipelineWaitUs),
        ])
    }

    /// What came since `before`, per frame.
    fn since(self, before: Counters, frames: f64) -> [f64; COUNTERS] {
        let mut out = [0.0; COUNTERS];
        for (i, out) in out.iter_mut().enumerate() {
            let (was, is) = (before.0[i], self.0[i]);
            *out = if is >= was { is - was } else { is } as f64 / frames;
        }
        out
    }
}

/// The text. `c`: [`Counters`] per frame, `ms` a frame's time, `worst` the
/// longest frame's, `cost` what this takes of a frame, in microseconds.
fn text(c: &[f64; COUNTERS], ms: f64, worst: f64, cost: f64, host: &Host) -> Vec<String> {
    let gb = |bytes: u64| bytes as f64 / (1u64 << 30) as f64;
    let (working, private) = crate::copystat::process_memory();
    let [budget, used, _, shared] = host.video_memory().unwrap_or_default();
    let idle = (c[1] / 1e3).min(ms);
    // The frame-time line's last numbers (every five seconds), once there is one.
    let stalls = super::frametime::LAST.lock().ok().and_then(|last| *last);
    let _ = stalls;
    let fps = 1e3 / ms.max(0.001);
    let low1_ms = worst.max(ms);
    let low1_fps = 1e3 / low1_ms.max(0.1);
    let lines = vec![
        match crate::fg::shown_per_frame() {
            1 => format!("{fps:.0}|{ms:.1} ms"),
            n => format!("{:.0}|{ms:.1} ms", f64::from(n) * fps),
        },
        format!("1% min|{low1_fps:.0} fps  {low1_ms:.0} ms"),
        format!("mas largo|{low1_fps:.0} fps  {worst:.0} ms"),
        format!("GPU|{:.1} ms  {:.0} drw", (ms - idle).max(0.0), c[10]),
        format!("RAM|{:.1} GB  ({:.1})", gb(private), gb(working)),
        format!("VRAM|{:.2} / {:.2} GB", gb(used), gb(budget)),
        "__VRAM_BAR__".to_owned(),
        format!("Shared|{:.1} GB", gb(shared)),
        format!("CPU|{:.0} ms  rec {:.0}", c[0] / 1e3, c[9] / 1e6),
        format!("Copias|up {:.0}M  tex {:.0}M", c[7] / 1e6, c[4] / 1e6),
        format!("Drops|{:.0}  hud {:.0} us", c[8], cost),
    ];
    lines
}

/// The buffers of a box that size and format.
struct Buffers {
    format: DXGI_FORMAT,
    scale: u32,
    pitch: u32,
    uploads: Vec<(ID3D12Resource, *mut u8)>,
    card: ID3D12Resource,
    /// The upload written last.
    turn: usize,
    /// It is not in the card's buffer yet.
    fresh: bool,
}

// SAFETY: free-threaded resources, and memory only written under the presenter's lock.
unsafe impl Send for Buffers {}

impl Buffers {
    fn new(host: &Host, format: DXGI_FORMAT, scale: u32) -> Option<Buffers> {
        let (width, height) = size(scale);
        let pitch = (width * colours(format)?[0].len() as u32).next_multiple_of(256);
        let bytes = u64::from(pitch) * u64::from(height);
        let uploads = (0..UPLOADS).map(|_| host.upload_buffer(bytes)).collect::<Option<Vec<_>>>()?;
        let heap = D3D12_HEAP_PROPERTIES {
            Type: D3D12_HEAP_TYPE_DEFAULT,
            ..Default::default()
        };
        let desc = D3D12_RESOURCE_DESC {
            Dimension: D3D12_RESOURCE_DIMENSION_BUFFER,
            Width: bytes,
            Height: 1,
            DepthOrArraySize: 1,
            MipLevels: 1,
            SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
            Layout: D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            ..Default::default()
        };
        let mut card: Option<ID3D12Resource> = None;
        // SAFETY: plain creation of a buffer.
        unsafe {
            host.device
                .CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, D3D12_RESOURCE_STATE_COMMON, None, &mut card)
                .ok()?;
        }
        Some(Buffers { format, scale, pitch, uploads, card: card?, turn: 0, fresh: false })
    }

    fn write(&mut self, lines: &[String], history: &[f32], vram_pct: f32) {
        let Some(colours) = colours(self.format) else { return };
        let picture = painted(lines, history, vram_pct, self.scale, self.format, colours, self.pitch as usize);
        self.turn = (self.turn + 1) % UPLOADS;
        // SAFETY: a mapped upload buffer of the picture's size, which the card read a second or more ago.
        unsafe { std::ptr::copy_nonoverlapping(picture.as_ptr(), self.uploads[self.turn].1, picture.len()) };
        self.fresh = true;
    }
}

/// The panel of a presenter.
pub(super) struct Panel {
    since: Instant,
    frames: u32,
    last: Instant,
    worst: f64,
    /// What this took since the last text.
    cost: Duration,
    before: Counters,
    lines: Vec<String>,
    history: Vec<f32>,
    vram_pct: f32,
    changed: bool,
    buffers: Option<Buffers>,
    failed: bool,
}

impl Panel {
    pub(super) fn new() -> Panel {
        let now = Instant::now();
        Panel {
            since: now,
            frames: 0,
            last: now,
            worst: 0.0,
            cost: Duration::ZERO,
            before: Counters::default(),
            lines: Vec::new(),
            history: Vec::with_capacity(64),
            vram_pct: 0.0,
            changed: false,
            buffers: None,
            failed: false,
        }
    }

    /// A frame was presented; `line`: the counters go back to 0 right behind
    /// this call. (Not shown it asks for the key's state and no more.)
    pub(super) fn frame(&mut self, line: bool) {
        if pressed() {
            shown().fetch_xor(true, Ordering::Relaxed);
        }
        if !shown().load(Ordering::Relaxed) {
            self.frames = 0;
            return;
        }
        let now = Instant::now();
        if self.frames == 0 && now - self.last > 2 * EVERY {
            // (Shown from here on.)
            (self.since, self.last, self.worst, self.before) = (now, now, 0.0, Counters::now());
            self.frames = 0;
        }
        self.frames += 1;
        let dt_ms = (now - self.last).as_secs_f64() * 1e3;
        self.worst = self.worst.max(dt_ms);
        if self.history.len() >= 48 {
            self.history.remove(0);
        }
        self.history.push(dt_ms as f32);
        self.last = now;
        let elapsed = now - self.since;
        if elapsed < EVERY && !(line && elapsed * 2 >= EVERY) {
            return;
        }
        let Some(host) = super::host() else { return };
        let frames = f64::from(self.frames);
        let counters = Counters::now();
        let c = counters.since(self.before, frames);
        self.before = counters;
        let cost = self.cost.as_secs_f64() * 1e6 / frames;
        let [budget, used, _, _] = host.video_memory().unwrap_or_default();
        self.vram_pct = if budget > 0 { (used as f64 / budget as f64) as f32 } else { 0.0 };
        self.lines = text(&c, elapsed.as_secs_f64() * 1e3 / frames, self.worst, cost, host);
        self.changed = true;
        (self.since, self.frames, self.worst) = (now, 0, 0.0);
        self.cost = now.elapsed();
    }

    /// Records the copy of the box onto `back`, a buffer of the swap chain of
    /// that size and format in the state to be copied into.
    pub(super) fn draw(
        &mut self,
        host: &Host,
        list: &HostList,
        back: &ID3D12Resource,
        (width, height): (u32, u32),
        format: DXGI_FORMAT,
    ) {
        if !shown().load(Ordering::Relaxed) || self.lines.is_empty() || self.failed {
            return;
        }
        let began = Instant::now();
        // Not the title's: the frame recorder leaves it out.
        let _ours = crate::replay::record::unrecorded();
        let scale = scale(height);
        if self.buffers.as_ref().is_none_or(|b| (b.format, b.scale) != (format, scale)) {
            // (What the card may still read stays: a picture's size changes once or twice in a run.)
            std::mem::forget(self.buffers.take());
            self.buffers = Buffers::new(host, format, scale);
            self.failed = self.buffers.is_none();
            self.changed = true;
        }
        let Some(buffers) = &mut self.buffers else { return };
        if std::mem::take(&mut self.changed) {
            buffers.write(&self.lines, &self.history, self.vram_pct);
        }
        let (w, h) = size(scale);
        let list = &list.list;
        // SAFETY: an open list and live resources; the box lies within both.
        unsafe {
            if std::mem::take(&mut buffers.fresh) {
                list.CopyResource(&buffers.card, &buffers.uploads[buffers.turn].0);
                list.ResourceBarrier(&[transition(
                    &buffers.card,
                    D3D12_RESOURCE_STATE_COPY_DEST,
                    D3D12_RESOURCE_STATE_COPY_SOURCE,
                )]);
            }
            let from = D3D12_TEXTURE_COPY_LOCATION {
                pResource: std::mem::transmute_copy(&buffers.card),
                Type: D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 {
                    PlacedFootprint: D3D12_PLACED_SUBRESOURCE_FOOTPRINT {
                        Offset: 0,
                        Footprint: D3D12_SUBRESOURCE_FOOTPRINT {
                            Format: format,
                            Width: w,
                            Height: h,
                            Depth: 1,
                            RowPitch: buffers.pitch,
                        },
                    },
                },
            };
            let to = D3D12_TEXTURE_COPY_LOCATION {
                pResource: std::mem::transmute_copy(back),
                Type: D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 { SubresourceIndex: 0 },
            };
            let part = D3D12_BOX {
                left: 0,
                top: 0,
                front: 0,
                right: w.min(width),
                bottom: h.min(height),
                back: 1,
            };
            list.CopyTextureRegion(&to, 0, 0, 0, &from, Some(&part));
        }
        self.cost += began.elapsed();
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// Every character the lines use has its own picture, and no two look
    /// alike.
    #[test]
    fn characters_differ() {
        let used: Vec<u8> = (b'0'..=b'9').chain(b'A'..=b'Z').chain(*b"./- ").collect();
        for (i, a) in used.iter().enumerate() {
            assert_ne!(glyph(*a), glyph(b'#'), "{} has a picture", *a as char);
            assert!(glyph(*a).iter().all(|row| row >> GLYPH.0 == 0));
            for b in &used[i + 1..] {
                assert_ne!(glyph(*a), glyph(*b), "{} {}", *a as char, *b as char);
            }
        }
    }

    #[test]
    fn a_box_is_painted() {
        let lines = vec!["I".to_owned(), " i".to_owned()];
        for scale in [1, 2, 4] {
            let (width, height) = size(scale);
            let pitch = (width * 4).next_multiple_of(256) as usize;
            let colours = colours(DXGI_FORMAT_R10G10B10A2_UNORM).unwrap();
            let picture = painted(&lines, scale, colours, pitch);
            assert_eq!(picture.len(), pitch * height as usize);
            let at = |x: u32, y: u32| &picture[y as usize * pitch + x as usize * 4..][..4];
            // The rim is black, the first letter's top row lit in its middle.
            assert_eq!(at(0, 0), colours[0]);
            assert_eq!(at((RIM + 2) * scale, RIM * scale), colours[1]);
            assert_eq!(at((RIM + 2) * scale + scale - 1, RIM * scale + scale - 1), colours[1]);
            assert_eq!(at(RIM * scale, RIM * scale), colours[0]);
            // Small letters are shown as capitals, a line and a cell on.
            assert_eq!(at((RIM + CELL.0 + 2) * scale, (RIM + CELL.1) * scale), colours[1]);
            // Nothing past a line's end.
            assert_eq!(at((RIM + CELL.0 * 2 + 2) * scale, (RIM + CELL.1) * scale), colours[0]);
        }
    }

    #[test]
    fn counters_that_went_back_to_nothing_count_from_there() {
        let (mut a, mut b) = (Counters::default(), Counters::default());
        (a.0[0], b.0[0]) = (10, 30);
        (a.0[1], b.0[1]) = (50, 20);
        let c = b.since(a, 10.0);
        assert_eq!((c[0], c[1]), (2.0, 2.0));
    }
}
