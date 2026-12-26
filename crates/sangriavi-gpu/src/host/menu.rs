//! SangriaVI F1 Settings Menu — VODKA 0.8.1 inspired tabbed overlay with
//! live VRAM bar, live FPS badge, contextual Spanish descriptions, and Scale2x font.
//! F1 shows/hides, Tab switches tabs, Up/Down pick, Left/Right change, Enter runs actions, Esc closes.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::Duration;

use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows_sys::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, VK_DOWN, VK_ESCAPE, VK_F1, VK_LEFT, VK_RETURN, VK_RIGHT, VK_TAB, VK_UP,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{GetForegroundWindow, GetWindowThreadProcessId};

use super::font::colours;
use super::{Host, HostList, transition};

/// VODKA 0.8.1-style Tabbed F1 Menu canvas (860x500 px at 1x, crisp Scale2x 10x18 font).
const BASE_W: u32 = 860;
const BASE_H: u32 = 500;
const CHAR_W: u32 = 11;
const LINE_H: u32 = 20;
const ROW_H: u32 = 28;
const ROWS: usize = 12;
const UPLOADS: usize = 4;

const TABS: [&str; 4] = ["Graficos", "Pantalla", "Motor", "Sistema"];

/// A setting: tab index, env var, label, values, live flag, and Spanish description.
struct Item {
    tab: usize,
    var: &'static str,
    label: &'static str,
    values: &'static [(&'static str, &'static str)],
    live: bool,
    desc: &'static str,
}

const OFF_ON: &[(&str, &str)] = &[("0", "OFF"), ("1", "ON")];
const UNSET_ON: &[(&str, &str)] = &[("", "OFF"), ("1", "ON")];

#[rustfmt::skip]
const ITEMS: &[Item] = &[
    // TAB 0: GRAFICOS
    Item { tab: 0, var: "SANGRIAVI_UPSCALE", label: "Reescalado", values: &[("stretch", "STRETCH"), ("dlss", "DLSS"), ("", "JUEGO (FSR)")], live: false, desc: "Stretch es el mas rapido en GTX 750 Ti y GPUs sin RTX. DLSS requiere NVIDIA RTX." },
    Item { tab: 0, var: "SANGRIAVI_RENDER_SCALE", label: "Escala interna 3D", values: &[("0.3333", "0.333 ULTRA"), ("0.5", "0.5 PERF"), ("0.6", "0.6 BAL"), ("0.6667", "0.667 CAL"), ("0.75", "0.75"), ("", "JUEGO"), ("1", "1.0 NATIVO")], live: false, desc: "Resolucion interna 3D antes de reescalar. 0.333 en 720p da el maximo rendimiento en 2 GB." },
    Item { tab: 0, var: "SANGRIAVI_OPTISIX", label: "OptiSIX Draw-Calls", values: &[("ultra", "ULTRA 2GB"), ("extreme", "EXTREMO 2GB"), ("balanced", "EQUIL"), ("ini", "OPTISIX.INI"), ("off", "OFF")], live: false, desc: "Parches nativos de motor (sombras/LOD/poblacion/arboles) para multiplicar FPS. Necesita reiniciar." },
    Item { tab: 0, var: "SANGRIAVI_VIEW_DIST", label: "Distancia Chunks", values: &[("", "PRESET"), ("4", "300m"), ("5", "200m"), ("6", "150m"), ("7", "100m"), ("8", "50m"), ("2", "750m"), ("1", "1000m")], live: false, desc: "Distancia de dibujado del mundo estilo chunks de Minecraft. 100m-200m sube FPS en 2 GB. Necesita reiniciar." },
    Item { tab: 0, var: "SANGRIAVI_NO_MAIN_SHADOWS", label: "Sombras sol OFF", values: &[("", "PRESET"), ("1", "OFF (+FPS)"), ("0", "ON")], live: false, desc: "Desactiva sombras solares en cascada + baja intensidad solar para evitar brillo quemado. Necesita reiniciar." },
    Item { tab: 0, var: "SANGRIAVI_NO_TREES", label: "Ocultar arboles", values: &[("", "PRESET"), ("1", "SI (+FPS)"), ("0", "NO")], live: false, desc: "Oculta arboles del g-buffer (colisiones siguen). Gran subida de FPS en 2 GB. Necesita reiniciar." },
    Item { tab: 0, var: "SANGRIAVI_NO_GRASS", label: "Ocultar pasto", values: &[("", "PRESET"), ("1", "SI (+FPS)"), ("0", "NO")], live: false, desc: "Oculta pasto del g-buffer para rascar mas FPS en GPUs antiguas. Necesita reiniciar." },
    Item { tab: 0, var: "SANGRIAVI_CUSTOM_RPF", label: "Mods .RPF (RPF9)", values: &[("", "OFF"), ("1", "ON")], live: false, desc: "Activa el bypass RPF9 nativo para cargar archivos .rpf modificados o comprimidos sin tocar Bink2Scarlett.dll." },
    Item { tab: 0, var: "SANGRIAVI_RENDER_SCALE_MIN", label: "Escala dinamica min", values: &[("", "JUEGO"), ("0.5", "0.5"), ("0.6667", "0.667"), ("0.75", "0.75")], live: false, desc: "Limite minimo de la resolucion dinamica propia del juego si no fijas escala manual." },
    Item { tab: 0, var: "SANGRIAVI_BVH_BUILDER", label: "Ray Tracing (RT)", values: &[("", "OFF"), ("1", "ON")], live: false, desc: "Iluminacion y sombras por trazado de rayos. Desactivar ahorra ~600 MB VRAM y dobla FPS." },
    Item { tab: 0, var: "SANGRIAVI_AMBIENT", label: "Luz ambiental (sin RT)", values: &[("1.4", "1.4 CLARO"), ("1.2", "1.2 MEDIO"), ("0.8", "0.8 OSCURO"), ("1.8", "1.8 ALTO"), ("0", "OFF")], live: false, desc: "Iluminacion ambiental cuando RT esta OFF. 1.4 evita caras e interiores negros." },
    Item { tab: 0, var: "SANGRIAVI_AMBIENT_AIR", label: "Limite niebla/aire", values: &[("1.5", "1.5"), ("1", "1.0"), ("2", "2.0"), ("", "NINGUNO")], live: false, desc: "Controla el brillo maximo de la niebla atmosferica sin Ray Tracing." },
    Item { tab: 0, var: "SANGRIAVI_FRAME_GEN", label: "DLSS Frame Gen", values: &[("", "OFF"), ("2", "2X"), ("3", "3X"), ("4", "4X")], live: false, desc: "Generacion de fotogramas DLSS (solo RTX 40/50, incompatible con Ray Tracing)." },
    Item { tab: 0, var: "SANGRIAVI_FSR_FRAMEGEN", label: "FSR 3 Frame Gen 2X", values: UNSET_ON, live: false, desc: "Generacion de fotogramas AMD FSR 3 (2X) para GPUs RTX 20/30 y RDNA." },
    Item { tab: 0, var: "SANGRIAVI_SOFT_FG", label: "Frame Gen 2x (Universal)", values: &[("", "OFF"), ("1", "2X MOTION"), ("2", "2X FAST")], live: true, desc: "Generacion de fotogramas 2X universal FL 11_0 (funciona en GTX 750 Ti y cualquier GPU D3D12)." },
    Item { tab: 0, var: "SANGRIAVI_SHADOW_RATE", label: "Tasa de sombras", values: &[("1", "1X FULL"), ("2", "1/2 RATE"), ("3", "1/3 RATE"), ("4", "1/4 RATE")], live: true, desc: "Actualiza mapas de sombras cada N frames sin parpadeos. 1/2 ahorra hasta 30% de GPU." },
    Item { tab: 0, var: "SANGRIAVI_AMBIENT_RATE", label: "Tasa luz GI", values: &[("1", "1X FULL"), ("2", "1/2 RATE"), ("3", "1/3 RATE"), ("4", "1/4 RATE")], live: true, desc: "Frecuencia del calculo GI sin RT. 1/2 reduce coste GPU manteniendo caras e interiores limpios." },
    Item { tab: 0, var: "SANGRIAVI_NAN_SCRUB", label: "Limpiar NaN shaders", values: OFF_ON, live: false, desc: "Evita destellos negros o artefactos por valores NaN en shaders traducidos." },

    // TAB 1: PANTALLA
    Item { tab: 1, var: "SANGRIAVI_FULLSCREEN", label: "Pantalla completa", values: UNSET_ON, live: false, desc: "Abre la ventana sin bordes a pantalla completa. Tambien puedes pulsar Alt+Enter." },
    Item { tab: 1, var: "SANGRIAVI_ASPECT", label: "Relacion de aspecto", values: &[("", "16:9 JUEGO"), ("21:9", "21:9 ULTRA"), ("32:9", "32:9 SUPER"), ("auto", "PANTALLA")], live: false, desc: "Forma de la ventana del juego (16:9 estandar o soporte ultrawide)." },
    Item { tab: 1, var: "SANGRIAVI_PRESENT_SCALE", label: "Ajuste de imagen", values: &[("", "VENTANA"), ("fit", "BARRAS"), ("stretch", "ESTIRAR")], live: true, desc: "Como se encaja la imagen si la ventana tiene otra proporcion." },
    Item { tab: 1, var: "SANGRIAVI_FPS_CAP", label: "Limite de FPS", values: &[("", "JUEGO 60"), ("30", "30 FPS"), ("60", "60 FPS"), ("120", "120 FPS"), ("0", "SIN LIMITE")], live: true, desc: "Limitar FPS estabiliza el frametime y reduce calor en la GPU." },
    Item { tab: 1, var: "SANGRIAVI_FRAME_PACING", label: "Frame Pacing suave", values: &[("1", "ON"), ("0", "OFF")], live: false, desc: "Suaviza los picos de frametime con temporizador de alta precision (+20% 1% lows)." },
    Item { tab: 1, var: "SANGRIAVI_PANEL", label: "HUD Rendimiento (F3)", values: UNSET_ON, live: true, desc: "Muestra u oculta el panel de FPS, grafica de frametime y barra de VRAM." },
    Item { tab: 1, var: "SANGRIAVI_FPS_LINE", label: "FPS simple arriba", values: &[("1", "ON"), ("0", "OFF")], live: true, desc: "Muestra solo el texto de FPS en la esquina cuando el HUD F3 esta oculto." },
    Item { tab: 1, var: "SANGRIAVI_VIPATCH_NO_VIGNETTE", label: "Quitar vineta", values: UNSET_ON, live: false, desc: "Elimina el oscurecimiento en las esquinas de la pantalla (VI-Patch)." },
    Item { tab: 1, var: "SANGRIAVI_MENU_CONSOLE", label: "Perfil de consola", values: &[("series-s", "SERIES S"), ("series-x", "SERIES X")], live: false, desc: "Series S consume mucha menos VRAM y es obligatorio para GPUs de 2-8 GB." },

    // TAB 2: MOTOR
    Item { tab: 2, var: "SANGRIAVI_CARD_BUFFERS_MB", label: "Buffers GPU (MB)", values: &[("256", "256 MB"), ("384", "384 MB"), ("512", "512 MB"), ("1024", "1024 MB"), ("1536", "1536 MB"), ("0", "AUTO")], live: false, desc: "Memoria VRAM reservada para copias de buffers. 256-384 MB es ideal en 2 GB." },
    Item { tab: 2, var: "SANGRIAVI_RELAY", label: "Relay triangulos", values: &[("2", "2 RAPIDO"), ("1", "1 MEDIO"), ("0", "0 OFF")], live: false, desc: "Acelera el envio de geometria y listas de comandos a la tarjeta grafica." },
    Item { tab: 2, var: "SANGRIAVI_RELAY_COPY", label: "Cola copias Relay", values: OFF_ON, live: false, desc: "Separa las copias a una cola dedicada para reducir esperas de CPU." },
    Item { tab: 2, var: "SANGRIAVI_CARD_STEPS", label: "Pasos en GPU", values: &[("2", "2"), ("1", "1"), ("0", "0 OFF")], live: false, desc: "Ejecuta copias y pasos intermedios directamente en la GPU." },
    Item { tab: 2, var: "SANGRIAVI_FETCH_CHECK", label: "Comprobar lecturas", values: OFF_ON, live: false, desc: "Evita lecturas innecesarias desde VRAM hacia RAM." },
    Item { tab: 2, var: "SANGRIAVI_WIDE_BACK", label: "Copia ancha", values: OFF_ON, live: false, desc: "Agrupa transferencias de vuelta para reducir llamadas al driver." },
    Item { tab: 2, var: "SANGRIAVI_OWN_UPSCALER", label: "Upscaler del juego", values: UNSET_ON, live: false, desc: "Activa el camino de reescalado interno compatible con Stretch/DLSS." },
    Item { tab: 2, var: "SANGRIAVI_DLSS_PRESET", label: "Modelo DLSS", values: &[("", "DEFECTO K"), ("K", "K TRANSF"), ("J", "J TRANSF"), ("M", "M TRANSF")], live: false, desc: "Preset del modelo neuronal DLSS (solo NVIDIA RTX)." },
    Item { tab: 2, var: "SANGRIAVI_DLSS_SHARPNESS", label: "Nitidez DLSS", values: &[("0", "0"), ("0.25", "0.25"), ("0.5", "0.5"), ("0.75", "0.75"), ("1", "1.0")], live: true, desc: "Ajusta la nitidez del filtro de reescalado en tiempo real." },
    Item { tab: 2, var: "SANGRIAVI_ADAPTER", label: "Tarjeta grafica", values: &[("", "AUTO WIN"), ("#0", "GPU 0"), ("#1", "GPU 1"), ("#2", "GPU 2")], live: false, desc: "Fuerza una tarjeta grafica concreta si tienes grafica integrada + dedicada." },

    // TAB 3: SISTEMA
    Item { tab: 3, var: "SANGRIAVI_TEXTURE_NO_WAIT", label: "Texturas sin espera", values: OFF_ON, live: false, desc: "OFF es mas estable en 2 GB VRAM; ON evita pausas si sobra VRAM." },
    Item { tab: 3, var: "SANGRIAVI_TEXTURE_BLOCK_MB", label: "Bloques de texturas", values: &[("", "64 MB"), ("32", "32 MB"), ("16", "16 MB"), ("8", "8 MB"), ("4", "4 MB")], live: false, desc: "MB de cada bloque del pool de texturas y buffers pequenos. Menos MB = menos VRAM desaprovechada. Necesita reiniciar." },
    Item { tab: 3, var: "SANGRIAVI_THIN", label: "Modo Thin VRAM", values: OFF_ON, live: false, desc: "Reduce el tamano de recursos internos para ahorrar memoria de video." },
    Item { tab: 3, var: "SANGRIAVI_JOIN_COPIES", label: "Unir copias GPU", values: OFF_ON, live: false, desc: "Combina pequenas copias en lotes para bajar el uso de CPU." },
    Item { tab: 3, var: "SANGRIAVI_JOIN_PARTS", label: "Lote de copias", values: &[("8", "8"), ("4", "4"), ("16", "16"), ("1", "1")], live: false, desc: "Cuantas copias consecutivas unir en un solo envio." },
    Item { tab: 3, var: "SANGRIAVI_UPLOAD_AHEAD", label: "Subida anticipada", values: OFF_ON, live: false, desc: "Prepara los datos de la escena antes del comando de dibujo." },
    Item { tab: 3, var: "SANGRIAVI_INDIRECT_WINDOW", label: "Ventana indirecta", values: OFF_ON, live: false, desc: "Optimiza los buffers de dibujo indirecto del motor." },
    Item { tab: 3, var: "SANGRIAVI_PIPELINE_WAIT_MS", label: "Espera shaders (ms)", values: &[("0", "0 SALTAR"), ("1000", "1000"), ("10000", "10000")], live: false, desc: "0 evita congelaciones esperando compilacion de shaders en vivo." },
    Item { tab: 3, var: "SANGRIAVI_DYNAMIC_SLOTS", label: "Slots descriptores", values: &[("524288", "524288"), ("262144", "262144"), ("1000000", "1000000")], live: false, desc: "Tamano del heap de descriptores dinamicos D3D12." },
    Item { tab: 3, var: "SANGRIAVI_D3D12_DRED", label: "Diagnostico DRED", values: &[("light", "LIGERO"), ("", "OFF")], live: false, desc: "Registra migas de pan si ocurre un Device Lost en la GPU." },
];

const ACTIONS: [(&str, &str); 4] = [
    ("GUARDAR Y REINICIAR", "Guarda los cambios en el perfil y reinicia SangriaVI ahora."),
    ("GUARDAR CAMBIOS", "Guarda los cambios para la proxima vez que abras el juego."),
    ("RESTABLECER DEFECTO", "Borra ajustes guardados y vuelve al perfil automatico."),
    ("CERRAR MENU", "Cierra este panel y vuelve al juego (o pulsa F1 / Esc)."),
];

fn get(var: &str) -> String {
    std::env::var(var).unwrap_or_default()
}

fn fps_line_on() -> &'static AtomicBool {
    static ON: OnceLock<AtomicBool> = OnceLock::new();
    ON.get_or_init(|| AtomicBool::new(std::env::var_os("SANGRIAVI_FPS_LINE").is_none_or(|v| v != "0")))
}

fn fps_line() -> Option<String> {
    if !fps_line_on().load(Ordering::Relaxed) {
        return None;
    }
    #[cfg(feature = "diagnostics")]
    if super::panel::shown().load(Ordering::Relaxed) {
        return None;
    }
    if sangriavi_menu::work() & sangriavi_menu::DRAW != 0 {
        return None;
    }
    let fps = f64::from(super::METER_FPS_TENTHS.load(Ordering::Relaxed)) / 10.0;
    if fps <= 0.0 {
        return None;
    }
    let line = match crate::fg::shown_per_frame() {
        1 => format!("FPS: {fps:.1}"),
        per => format!("FPS: {fps:.1}  FG: {:.1}", fps * f64::from(per)),
    };
    Some(match crate::pipeline::making() {
        0 => line,
        left => format!("{line}  SHADERS: {left}"),
    })
}

fn live(item: &Item) -> bool {
    item.live
        || (item.var == "SANGRIAVI_FRAME_GEN" && crate::fg::active())
        || (item.var == "SANGRIAVI_FSR_FRAMEGEN" && crate::fsr::live_swap_chain())
}

fn index_of(item: &Item, value: &str) -> Option<usize> {
    item.values.iter().position(|(v, _)| *v == value)
}

fn tab_indices(tab: usize) -> Vec<usize> {
    ITEMS.iter().enumerate().filter(|(_, it)| it.tab == tab).map(|(i, _)| i).collect()
}

fn keys() -> &'static Mutex<Vec<u16>> {
    static KEYS: OnceLock<Mutex<Vec<u16>>> = OnceLock::new();
    KEYS.get_or_init(|| {
        let _ = std::thread::Builder::new().name("settings menu keys".into()).spawn(|| {
            const WATCHED: [u16; 8] = [VK_F1, VK_UP, VK_DOWN, VK_LEFT, VK_RIGHT, VK_RETURN, VK_ESCAPE, VK_TAB];
            let mut was = [false; WATCHED.len()];
            loop {
                std::thread::sleep(Duration::from_millis(10));
                let mut process = 0;
                // SAFETY: plain queries; room for the answer.
                unsafe { GetWindowThreadProcessId(GetForegroundWindow(), &mut process) };
                let ours = process == std::process::id();
                for (i, &vk) in WATCHED.iter().enumerate() {
                    // SAFETY: a plain query.
                    let down = ours && unsafe { GetAsyncKeyState(i32::from(vk)) } < 0;
                    if down && !was[i] {
                        keys().lock().unwrap_or_else(|e| e.into_inner()).push(vk);
                    }
                    was[i] = down;
                }
            }
        });
        Mutex::new(Vec::new())
    })
}

const fn size(scale: u32) -> (u32, u32) {
    (BASE_W * scale, BASE_H * scale)
}

fn draw_str_m(buf: &mut [u8], pitch: usize, w: u32, h: u32, scale: u32, x0: u32, y0: u32, text: &str, col: [u8; 4], m: u32) {
    let mut cx = x0;
    for ch in text.chars() {
        let g = super::vodka_font::glyph(ch);
        for (gy, row) in g.iter().enumerate() {
            for (gx, &on) in row.iter().enumerate() {
                if !on { continue; }
                for dy in 0..(m * scale) {
                    let py = (y0 + gy as u32 * m) * scale + dy;
                    if py >= h { continue; }
                    for dx in 0..(m * scale) {
                        let px = (cx + gx as u32 * m) * scale + dx;
                        if px >= w { continue; }
                        let at = py as usize * pitch + px as usize * 4;
                        if at + 4 <= buf.len() { buf[at..at + 4].copy_from_slice(&col); }
                    }
                }
            }
        }
        cx += CHAR_W * m;
    }
}

fn fill_rect(buf: &mut [u8], pitch: usize, w: u32, h: u32, scale: u32, x0: u32, y0: u32, rw: u32, rh: u32, col: [u8; 4]) {
    let x_end = ((x0 + rw) * scale).min(w);
    let y_end = ((y0 + rh) * scale).min(h);
    let x_start = (x0 * scale).min(w);
    let y_start = (y0 * scale).min(h);
    for py in y_start..y_end {
        let row = py as usize * pitch;
        for px_i in x_start..x_end {
            let at = row + px_i as usize * 4;
            if at + 4 <= buf.len() { buf[at..at + 4].copy_from_slice(&col); }
        }
    }
}

fn draw_box_border(buf: &mut [u8], pitch: usize, w: u32, h: u32, scale: u32, x0: u32, y0: u32, rw: u32, rh: u32, col: [u8; 4]) {
    fill_rect(buf, pitch, w, h, scale, x0, y0, rw, 1, col);
    fill_rect(buf, pitch, w, h, scale, x0, y0 + rh.saturating_sub(1), rw, 1, col);
    fill_rect(buf, pitch, w, h, scale, x0, y0, 1, rh, col);
    fill_rect(buf, pitch, w, h, scale, x0 + rw.saturating_sub(1), y0, 1, rh, col);
}

fn wrap_text(text: &str, max_chars: usize) -> Vec<String> {
    let mut lines = Vec::new();
    let mut cur = String::new();
    for word in text.split_whitespace() {
        if !cur.is_empty() && cur.len() + 1 + word.len() > max_chars {
            lines.push(cur);
            cur = word.to_owned();
        } else {
            if !cur.is_empty() { cur.push(' '); }
            cur.push_str(word);
        }
    }
    if !cur.is_empty() { lines.push(cur); }
    lines
}

struct PaintData {
    fps_line_only: Option<String>,
    tab: usize,
    at: usize,
    rows: Vec<(String, String, bool, bool)>, // (label, value_text, is_live, is_changed)
    sel_title: String,
    sel_desc: String,
    sel_live: Option<bool>,
    note: String,
    fps: f64,
    vram_used_gb: f64,
    vram_budget_gb: f64,
    vram_shared_gb: f64,
}

fn painted(data: &PaintData, scale: u32, format: DXGI_FORMAT, colours: [&[u8]; 2], pitch: usize) -> Vec<u8> {
    let (w, h) = size(scale);
    let bytes = colours[0].len();
    let mut out = vec![0u8; pitch * h as usize];
    if bytes != 4 { return out; }
    let bgra = format.0 == 87;
    let px = |r: u8, g: u8, b: u8| -> [u8; 4] {
        if bgra { [b, g, r, 0xFF] } else { [r, g, b, 0xFF] }
    };

    let c_bg      = px(20, 19, 24);
    let c_card    = px(27, 25, 32);
    let c_topbar  = px(25, 23, 29);
    let c_border  = px(56, 52, 66);
    let c_crimson = px(217, 35, 79);
    let c_sel_bg  = px(38, 32, 46);
    let c_pill_bg = px(32, 30, 38);
    let c_white   = px(246, 246, 250);
    let c_label   = px(212, 210, 220);
    let c_muted   = px(142, 138, 154);
    let c_gold    = px(255, 196, 86);
    let c_green   = px(52, 211, 153);
    let c_amber   = px(251, 191, 36);
    let c_red     = px(248, 113, 113);

    // Compact FPS line mode when menu is closed
    if let Some(ref line) = data.fps_line_only {
        fill_rect(&mut out, pitch, w, h, scale, 0, 0, BASE_W, 38, c_bg);
        draw_str_m(&mut out, pitch, w, h, scale, 12, 10, line, c_gold, 1);
        return out;
    }

    // Full VODKA 0.8.1-style matte dark charcoal canvas
    fill_rect(&mut out, pitch, w, h, scale, 0, 0, BASE_W, BASE_H, c_bg);
    draw_box_border(&mut out, pitch, w, h, scale, 0, 0, BASE_W, BASE_H, c_border);
    // Top bar background + 2px crimson accent bar
    fill_rect(&mut out, pitch, w, h, scale, 1, 1, BASE_W - 2, 48, c_topbar);
    fill_rect(&mut out, pitch, w, h, scale, 1, 1, BASE_W - 2, 2, c_crimson);
    fill_rect(&mut out, pitch, w, h, scale, 1, 49, BASE_W - 2, 1, c_border);

    // Crimson "S" logo badge
    fill_rect(&mut out, pitch, w, h, scale, 18, 12, 28, 28, c_crimson);
    draw_str_m(&mut out, pitch, w, h, scale, 27, 17, "S", c_white, 1);

    // 4 VODKA-style Tabs (Tab key switches)
    let mut tx = 62u32;
    for (ti, tname) in TABS.iter().enumerate() {
        let tw = (tname.len() as u32) * CHAR_W + 24;
        if ti == data.tab {
            fill_rect(&mut out, pitch, w, h, scale, tx, 11, tw, 30, c_crimson);
            draw_str_m(&mut out, pitch, w, h, scale, tx + 12, 17, tname, c_white, 1);
        } else {
            draw_str_m(&mut out, pitch, w, h, scale, tx + 12, 17, tname, c_muted, 1);
        }
        tx += tw + 8;
    }

    // Close pill on top-right
    fill_rect(&mut out, pitch, w, h, scale, BASE_W - 122, 13, 104, 26, c_pill_bg);
    draw_box_border(&mut out, pitch, w, h, scale, BASE_W - 122, 13, 104, 26, c_border);
    draw_str_m(&mut out, pitch, w, h, scale, BASE_W - 112, 17, "Esc Cerr", c_label, 1);

    // Sub-header: Active section title + Live FPS badge on right
    let sub_title = match data.tab {
        0 => "Graficos y Reescalado",
        1 => "Pantalla y Overlays",
        2 => "Motor y Rendimiento",
        _ => "Sistema y Guardar",
    };
    draw_str_m(&mut out, pitch, w, h, scale, 20, 60, sub_title, c_white, 1);
    let fps_str = if data.fps >= 0.5 { format!("{:.0} FPS", data.fps) } else { "-- FPS".to_owned() };
    let fx = BASE_W - 22 - (fps_str.len() as u32) * CHAR_W;
    draw_str_m(&mut out, pitch, w, h, scale, fx, 60, &fps_str, c_gold, 1);

    // LEFT COLUMN: Settings rows (x = 18..568, y = 92..446)
    let total = data.rows.len();
    let first = data.at.saturating_sub(ROWS / 2).min(total.saturating_sub(ROWS));
    let mut cy = 94u32;
    for row_idx in first..(first + ROWS).min(total) {
        let (ref label, ref val, is_live, is_changed) = data.rows[row_idx];
        let selected = row_idx == data.at;
        if selected {
            fill_rect(&mut out, pitch, w, h, scale, 18, cy, 550, ROW_H - 2, c_sel_bg);
            fill_rect(&mut out, pitch, w, h, scale, 18, cy, 4, ROW_H - 2, c_crimson);
        }
        let lcol = if selected { c_white } else { c_label };
        let shown_label: String = label.chars().take(26).collect();
        draw_str_m(&mut out, pitch, w, h, scale, 28, cy + 4, &shown_label, lcol, 1);

        if !val.is_empty() {
            // Pill selector box on right of left column
            fill_rect(&mut out, pitch, w, h, scale, 368, cy + 2, 192, ROW_H - 6, c_pill_bg);
            if selected {
                draw_box_border(&mut out, pitch, w, h, scale, 368, cy + 2, 192, ROW_H - 6, c_crimson);
            } else {
                draw_box_border(&mut out, pitch, w, h, scale, 368, cy + 2, 192, ROW_H - 6, c_border);
            }
            let rtxt = if is_changed { format!("< {}* >", val) } else { format!("< {} >", val) };
            let rcol = if val == "ON" {
                c_green
            } else if val == "OFF" {
                c_muted
            } else if is_live {
                c_gold
            } else {
                c_white
            };
            let trimmed: String = rtxt.chars().take(16).collect();
            let rx = 368 + (192u32.saturating_sub(trimmed.len() as u32 * CHAR_W)) / 2;
            draw_str_m(&mut out, pitch, w, h, scale, rx, cy + 4, &trimmed, rcol, 1);
        }
        cy += ROW_H;
    }

    // RIGHT COLUMN (x = 584..842): Card 1 = VRAM bar, Card 2 = Description
    fill_rect(&mut out, pitch, w, h, scale, 584, 94, 258, 76, c_card);
    draw_box_border(&mut out, pitch, w, h, scale, 584, 94, 258, 76, c_border);
    draw_str_m(&mut out, pitch, w, h, scale, 596, 102, "VRAM", c_white, 1);
    let vram_ratio = if data.vram_budget_gb > 0.05 { (data.vram_used_gb / data.vram_budget_gb).clamp(0.0, 1.0) } else { 0.0 };
    let vram_col = if vram_ratio < 0.78 { c_green } else if vram_ratio < 0.94 { c_amber } else { c_red };
    let vtxt = format!("{:.2}/{:.2}G", data.vram_used_gb, data.vram_budget_gb);
    let vx = 830u32.saturating_sub(vtxt.len() as u32 * CHAR_W);
    draw_str_m(&mut out, pitch, w, h, scale, vx, 102, &vtxt, vram_col, 1);
    // VRAM bar
    fill_rect(&mut out, pitch, w, h, scale, 596, 128, 234, 8, px(42, 40, 52));
    let fill_w = ((234.0 * vram_ratio) as u32).clamp(2, 234);
    fill_rect(&mut out, pitch, w, h, scale, 596, 128, fill_w, 8, vram_col);
    let shtxt = format!("Shared: {:.1} GB", data.vram_shared_gb);
    draw_str_m(&mut out, pitch, w, h, scale, 596, 144, &shtxt, c_muted, 1);

    // Card 2: Contextual Help & Apply status
    fill_rect(&mut out, pitch, w, h, scale, 584, 182, 258, 266, c_card);
    draw_box_border(&mut out, pitch, w, h, scale, 584, 182, 258, 266, c_border);
    let title_short: String = data.sel_title.chars().take(21).collect();
    draw_str_m(&mut out, pitch, w, h, scale, 596, 194, &title_short, c_gold, 1);
    fill_rect(&mut out, pitch, w, h, scale, 596, 218, 234, 1, c_border);

    let mut dy = 228u32;
    for dl in wrap_text(&data.sel_desc, 21).into_iter().take(7) {
        draw_str_m(&mut out, pitch, w, h, scale, 596, dy, &dl, c_label, 1);
        dy += LINE_H;
    }

    if let Some(is_live) = data.sel_live {
        let (atxt, acol) = if is_live { ("Aplica: EN VIVO", c_green) } else { ("Aplica: Al reiniciar", c_amber) };
        draw_str_m(&mut out, pitch, w, h, scale, 596, 396, atxt, acol, 1);
    }
    if !data.note.is_empty() {
        let nshort: String = data.note.chars().take(21).collect();
        draw_str_m(&mut out, pitch, w, h, scale, 596, 420, &nshort, c_crimson, 1);
    }

    // Bottom Footer bar
    fill_rect(&mut out, pitch, w, h, scale, 1, BASE_H - 36, BASE_W - 2, 1, c_border);
    draw_str_m(&mut out, pitch, w, h, scale, 20, BASE_H - 27, "SangriaVI v2.0", c_muted, 1);
    let fhint = "Tab Pestana | Flechas | F1/Esc";
    let fhx = BASE_W - 20 - (fhint.len() as u32) * CHAR_W;
    draw_str_m(&mut out, pitch, w, h, scale, fhx, BASE_H - 27, fhint, c_muted, 1);

    out
}

struct Buffers {
    format: DXGI_FORMAT,
    scale: u32,
    pitch: u32,
    uploads: Vec<(ID3D12Resource, *mut u8)>,
    card: ID3D12Resource,
    turn: usize,
    fresh: bool,
    used: bool,
}

// SAFETY: free-threaded resources, and memory only written under the presenter's lock.
unsafe impl Send for Buffers {}

impl Buffers {
    fn new(host: &Host, format: DXGI_FORMAT, scale: u32) -> Option<Buffers> {
        let (width, height) = size(scale);
        let pitch = (width * colours(format)?[0].len() as u32).next_multiple_of(256);
        let bytes = u64::from(pitch) * u64::from(height);
        let uploads = (0..UPLOADS).map(|_| host.upload_buffer(bytes)).collect::<Option<Vec<_>>>()?;
        let heap = D3D12_HEAP_PROPERTIES { Type: D3D12_HEAP_TYPE_DEFAULT, ..Default::default() };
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
        Some(Buffers { format, scale, pitch, uploads, card: card?, turn: 0, fresh: false, used: false })
    }

    fn write(&mut self, data: &PaintData) {
        let Some(colours) = colours(self.format) else { return };
        let picture = painted(data, self.scale, self.format, colours, self.pitch as usize);
        self.turn = (self.turn + 1) % UPLOADS;
        // SAFETY: a mapped upload buffer of the picture's size, which the card read frames ago.
        unsafe { std::ptr::copy_nonoverlapping(picture.as_ptr(), self.uploads[self.turn].1, picture.len()) };
        self.fresh = true;
    }
}

pub(super) struct Menu {
    values: Vec<String>,
    started: Vec<String>,
    tab: usize,
    at: usize,
    note: String,
    changed: bool,
    painted: Option<String>,
    buffers: Option<Buffers>,
    failed: bool,
}

impl Menu {
    pub(super) fn new() -> Menu {
        let _ = keys();
        let values: Vec<String> = ITEMS.iter().map(|i| get(i.var)).collect();
        Menu { started: values.clone(), values, tab: 0, at: 0, note: String::new(), changed: true, painted: None, buffers: None, failed: false }
    }

    fn open() -> bool {
        crate::SETTINGS_MENU_OPEN.load(Ordering::Relaxed)
    }

    fn tab_len(&self) -> usize {
        let n = tab_indices(self.tab).len();
        if self.tab == 3 { n + ACTIONS.len() } else { n }
    }

    fn build_paint_data(&self, host: &Host, fps_line_only: Option<String>) -> PaintData {
        let idxs = tab_indices(self.tab);
        let mut rows = Vec::new();
        for &idx in &idxs {
            let item = &ITEMS[idx];
            let val = &self.values[idx];
            let shown = index_of(item, val).map_or_else(|| val.to_ascii_uppercase(), |i| item.values[i].1.to_owned());
            rows.push((item.label.to_owned(), shown, live(item), *val != self.started[idx]));
        }
        if self.tab == 3 {
            for (aname, _) in ACTIONS {
                rows.push((aname.to_owned(), String::new(), false, false));
            }
        }
        let (sel_title, sel_desc, sel_live) = if let Some(&idx) = idxs.get(self.at) {
            let item = &ITEMS[idx];
            (item.label.to_owned(), item.desc.to_owned(), Some(live(item)))
        } else if self.tab == 3 {
            let ai = self.at.saturating_sub(idxs.len()).min(ACTIONS.len() - 1);
            (ACTIONS[ai].0.to_owned(), ACTIONS[ai].1.to_owned(), None)
        } else {
            ("SangriaVI".to_owned(), "Ajustes del motor".to_owned(), None)
        };
        let fps = f64::from(super::METER_FPS_TENTHS.load(Ordering::Relaxed)) / 10.0;
        let [budget, used, _, shared] = host.video_memory().unwrap_or_default();
        let gb = |b: u64| b as f64 / (1u64 << 30) as f64;
        PaintData {
            fps_line_only,
            tab: self.tab,
            at: self.at,
            rows,
            sel_title,
            sel_desc,
            sel_live,
            note: self.note.clone(),
            fps,
            vram_used_gb: gb(used),
            vram_budget_gb: gb(budget),
            vram_shared_gb: gb(shared),
        }
    }

    fn change(&mut self, i: usize, step: isize) {
        let item = &ITEMS[i];
        let n = item.values.len() as isize;
        let now = index_of(item, &self.values[i]).map_or(-1, |x| x as isize);
        let next = if now < 0 { if step > 0 { 0 } else { n - 1 } } else { (now + step).rem_euclid(n) };
        self.values[i] = item.values[next as usize].0.to_owned();
        if live(item) {
            self.apply_live(i);
        }
        self.note.clear();
    }

    fn apply_live(&self, i: usize) {
        let (var, value) = (ITEMS[i].var, &self.values[i]);
        // SAFETY: environment variables updated live under std's lock.
        unsafe {
            if value.is_empty() { std::env::remove_var(var); } else { std::env::set_var(var, value); }
        }
        if var == "SANGRIAVI_FPS_CAP" { crate::frame::set_cap(value); }
        if var == "SANGRIAVI_FPS_LINE" { fps_line_on().store(value != "0", Ordering::Relaxed); }
        if var == "SANGRIAVI_PRESENT_SCALE" { crate::aspect::changed(); }
        if var == "SANGRIAVI_SOFT_FG" { crate::soft_fg::set_mode(value); }
        if var == "SANGRIAVI_SHADOW_RATE" { crate::draw::State::set_shadow_rate(value); }
        if var == "SANGRIAVI_AMBIENT_RATE" { crate::ambient::set_rate(value); }
        if var == "SANGRIAVI_PANEL" {
            #[cfg(feature = "diagnostics")]
            super::panel::shown().store(!value.is_empty(), Ordering::Relaxed);
        }
    }

    fn refresh_live(&mut self) {
        for (i, item) in ITEMS.iter().enumerate() {
            if !item.live { continue; }
            self.values[i] = match item.var {
                #[cfg(feature = "diagnostics")]
                "SANGRIAVI_PANEL" if super::panel::shown().load(Ordering::Relaxed) => "1".to_owned(),
                "SANGRIAVI_PANEL" => String::new(),
                var => get(var),
            };
        }
    }

    fn save(&mut self) -> bool {
        let Some(path) = std::env::var_os("SANGRIAVI_MENU_FILE") else {
            self.note = "GUARDADO SOLO SESION".to_owned();
            return false;
        };
        let mut kept: Vec<(String, String)> = std::fs::read_to_string(&path)
            .unwrap_or_default()
            .lines()
            .filter_map(|l| l.split_once('=').map(|(k, v)| (k.trim().to_owned(), v.trim().to_owned())))
            .filter(|(k, _)| k.starts_with("SANGRIAVI_"))
            .collect();
        for (i, item) in ITEMS.iter().enumerate() {
            if self.values[i] == self.started[i] { continue; }
            kept.retain(|(k, _)| k != item.var);
            kept.push((item.var.to_owned(), self.values[i].clone()));
        }
        let mut text = String::from("# Saved by SangriaVI F1 menu\r\n");
        for (k, v) in &kept { text.push_str(&format!("{k}={v}\r\n")); }
        match std::fs::write(&path, text) {
            Ok(()) => {
                self.started = self.values.clone();
                self.note = "GUARDADO OK!".to_owned();
                true
            }
            Err(_) => {
                self.note = "ERROR AL GUARDAR".to_owned();
                false
            }
        }
    }

    fn restart(&mut self) {
        use std::os::windows::process::CommandExt;
        let Some(play) = std::env::var_os("SANGRIAVI_MENU_PLAY") else {
            self.note = "REINICIA EL LAUNCHER".to_owned();
            return;
        };
        let play = play.to_string_lossy().replace('\'', "''");
        let args = get("SANGRIAVI_MENU_ARGS");
        let command = format!("Start-Sleep 3; & '{play}' {args}");
        const CREATE_NEW_CONSOLE: u32 = 0x10;
        if std::process::Command::new("powershell.exe")
            .args(["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", &command])
            .creation_flags(CREATE_NEW_CONSOLE)
            .spawn()
            .is_ok()
        {
            unsafe {
                use windows_sys::Win32::System::Threading::{GetCurrentProcess, TerminateProcess};
                TerminateProcess(GetCurrentProcess(), 0);
            }
            std::process::exit(0);
        }
        self.note = "ERROR AL REINICIAR".to_owned();
    }

    fn reset(&mut self) {
        if let Some(path) = std::env::var_os("SANGRIAVI_MENU_FILE") {
            let _ = std::fs::remove_file(path);
        }
        self.note = "RESTABLECIDO OK".to_owned();
    }

    pub(super) fn frame(&mut self) {
        let pressed = std::mem::take(&mut *keys().lock().unwrap_or_else(|e| e.into_inner()));
        if pressed.is_empty() { return; }
        for vk in pressed {
            let open = Self::open();
            if vk == VK_F1 || (open && vk == VK_ESCAPE) {
                crate::SETTINGS_MENU_OPEN.store(!open && vk == VK_F1, Ordering::Relaxed);
                if !open && vk == VK_F1 { self.refresh_live(); }
                self.note.clear();
                self.changed = true;
                continue;
            }
            if !open { continue; }
            let idxs = tab_indices(self.tab);
            let total = self.tab_len().max(1);
            match vk {
                VK_TAB => {
                    self.tab = (self.tab + 1) % TABS.len();
                    self.at = 0;
                    self.note.clear();
                }
                VK_UP => self.at = (self.at + total - 1) % total,
                VK_DOWN => self.at = (self.at + 1) % total,
                VK_LEFT => if let Some(&i) = idxs.get(self.at) { self.change(i, -1); },
                VK_RIGHT => if let Some(&i) = idxs.get(self.at) { self.change(i, 1); },
                VK_RETURN => {
                    if let Some(&i) = idxs.get(self.at) {
                        self.change(i, 1);
                    } else if self.tab == 3 {
                        match self.at.saturating_sub(idxs.len()) {
                            0 => { if self.save() { self.restart(); } }
                            1 => { self.save(); }
                            2 => self.reset(),
                            _ => crate::SETTINGS_MENU_OPEN.store(false, Ordering::Relaxed),
                        }
                    }
                }
                _ => {}
            }
            self.changed = true;
        }
    }

    pub(super) fn draw(&mut self, host: &Host, list: &HostList, back: &ID3D12Resource, (width, height): (u32, u32), format: DXGI_FORMAT) {
        if self.failed { return; }
        let open = Self::open();
        let line = if open { None } else { fps_line() };
        if !open && line.is_none() { return; }
        #[cfg(feature = "diagnostics")]
        let _ours = crate::replay::record::unrecorded();
        let scale = (height / 1080).max(1);
        if self.buffers.as_ref().is_none_or(|b| (b.format, b.scale) != (format, scale)) {
            std::mem::forget(self.buffers.take());
            self.buffers = Buffers::new(host, format, scale);
            self.failed = self.buffers.is_none();
            self.changed = true;
        }
        if self.painted != line {
            self.painted = line.clone();
            self.changed = true;
        }
        let paint_data = if self.changed { Some(self.build_paint_data(host, line.clone())) } else { None };
        let Some(buffers) = &mut self.buffers else { return };
        if let Some(ref data) = paint_data {
            self.changed = false;
            buffers.write(data);
        }
        let (w, h) = match &line {
            Some(l) => (((l.len() as u32 * CHAR_W + 24).min(BASE_W)) * scale, 38 * scale),
            None => size(scale),
        };
        let (w, h) = (w.min(width), h.min(height));
        let (x, y) = if line.is_some() { (0, 0) } else { ((width - w) / 2, (height - h) / 2) };
        let list = &list.list;
        // SAFETY: an open list and live resources; the box lies within both.
        unsafe {
            if std::mem::take(&mut buffers.fresh) {
                if std::mem::replace(&mut buffers.used, true) {
                    list.ResourceBarrier(&[transition(&buffers.card, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_COPY_DEST)]);
                }
                list.CopyResource(&buffers.card, &buffers.uploads[buffers.turn].0);
                list.ResourceBarrier(&[transition(&buffers.card, D3D12_RESOURCE_STATE_COPY_DEST, D3D12_RESOURCE_STATE_COPY_SOURCE)]);
            }
            let from = D3D12_TEXTURE_COPY_LOCATION {
                pResource: std::mem::transmute_copy(&buffers.card),
                Type: D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT,
                Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 {
                    PlacedFootprint: D3D12_PLACED_SUBRESOURCE_FOOTPRINT {
                        Offset: 0,
                        Footprint: D3D12_SUBRESOURCE_FOOTPRINT { Format: format, Width: size(scale).0, Height: size(scale).1, Depth: 1, RowPitch: buffers.pitch },
                    },
                },
            };
            let to = D3D12_TEXTURE_COPY_LOCATION {
                pResource: std::mem::transmute_copy(back),
                Type: D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX,
                Anonymous: D3D12_TEXTURE_COPY_LOCATION_0 { SubresourceIndex: 0 },
            };
            let part = D3D12_BOX { left: 0, top: 0, front: 0, right: w, bottom: h, back: 1 };
            list.CopyTextureRegion(&to, x, y, 0, &from, Some(&part));
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn values_cycle_both_ways() {
        let mut menu = Menu { values: ITEMS.iter().map(|i| i.values[0].0.to_owned()).collect(), started: Vec::new(), tab: 0, at: 0, note: String::new(), changed: false, painted: None, buffers: None, failed: false };
        menu.started = menu.values.clone();
        let n = ITEMS[0].values.len();
        for _ in 0..n { menu.change(0, 1); }
        assert_eq!(menu.values[0], ITEMS[0].values[0].0);
        menu.change(0, -1);
        assert_eq!(menu.values[0], ITEMS[0].values[n - 1].0);
    }
}
