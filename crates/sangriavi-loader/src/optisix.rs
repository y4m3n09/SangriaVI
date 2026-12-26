//! Native graphics, draw-call reduction & custom RPF9 patches for GTA VI (1.0.2.1 Xbox Series build),
//! adapted from OptiJuegos/OptiSIX (<https://github.com/OptiJuegos/OptiSIX>, MIT License).
//!
//! Copyright (c) 2026 OptiJuegos (MIT License) for the 1.0.2.1 patch sites and constants.
//! Integrated natively into `sangriavi-loader` so the patches apply directly to the mapped
//! `game_scarlett_master.exe` image with full byte verification, without replacing
//! `Bink2Scarlett.dll` and without conflicting with SangriaVI's own render-scale / texture /
//! lighting guards.
//!
//! Controlled by `SANGRIAVI_OPTISIX`:
//! - `off` / `0`       : disabled (ignores any local `optisix.ini`).
//! - `balanced`        : keeps sun shadows ON, cuts contact/local/grass shadows, mirrors, trails, post-FX, LOD 50%, pop 50%.
//! - `ultra` / `1`     : maximum clean-visual FPS for 2 GB GPUs (sun shadows ON, LOD 10%, 300 m, pop 25%).
//! - `extreme`         : absolute maximum FPS for 2 GB GPUs (sun shadows OFF + SunReduction=1, no trees/grass, 100 m, LOD 5%, pop 10%).
//! - `ini` (or unset)  : reads `optisix.ini` from `SANGRIAVI_OPTISIX_INI` or CWD if present.
//!
//! Granular overrides (work on top of any preset or standalone):
//! - `SANGRIAVI_VIEW_DIST=1..9`       : chunk/view distance (1=1000m .. 9=25m)
//! - `SANGRIAVI_NO_MAIN_SHADOWS=1|0`  : disable cascaded sun shadows (auto-enables SunReduction=1 to avoid blowout)
//! - `SANGRIAVI_SUN_REDUCTION=0|1|2`  : directional sun multiplier (0=original 14.75, 1=2.0, 2=0.01)
//! - `SANGRIAVI_NO_TREES=1|0`         : skip g-buffer tree pass
//! - `SANGRIAVI_NO_GRASS=1|0`         : skip g-buffer grass pass
//! - `SANGRIAVI_POP_DENSITY=10..100`  : crowd & traffic density percentage
//! - `SANGRIAVI_CUSTOM_RPF=1|0`       : bypass RPF9 signature verifier (allows modded/compressed .rpf archives)

use std::collections::HashMap;
use std::path::{Path, PathBuf};

use crate::hooks::{self, Patch};

/// Environment variable selecting the OptiSIX optimization preset (`off`, `balanced`, `ultra`, `extreme`, `ini`).
pub(crate) const OPTISIX_ENV: &str = "SANGRIAVI_OPTISIX";
/// Optional explicit path to an `optisix.ini` file.
pub(crate) const OPTISIX_INI_ENV: &str = "SANGRIAVI_OPTISIX_INI";
/// Optional override for camera far-clip / chunk view distance (1=1000m .. 9=25m, 0=preset/original).
pub(crate) const VIEW_DIST_ENV: &str = "SANGRIAVI_VIEW_DIST";
/// Optional override to disable main sun shadows (`1` = off + SunReduction=1, `0` = keep).
pub(crate) const NO_MAIN_SHADOWS_ENV: &str = "SANGRIAVI_NO_MAIN_SHADOWS";
/// Optional directional sun strength reduction (`0`=original, `1`=2.0 soft sun, `2`=0.01).
pub(crate) const SUN_REDUCTION_ENV: &str = "SANGRIAVI_SUN_REDUCTION";
/// Optional override to skip tree g-buffer pass (`1` = hide trees).
pub(crate) const NO_TREES_ENV: &str = "SANGRIAVI_NO_TREES";
/// Optional override to skip grass g-buffer pass (`1` = hide grass).
pub(crate) const NO_GRASS_ENV: &str = "SANGRIAVI_NO_GRASS";
/// Optional override for crowd & traffic density (`10`, `25`, `50`, `75`, `100`).
pub(crate) const POP_DENSITY_ENV: &str = "SANGRIAVI_POP_DENSITY";
/// Optional RPF9 signature verifier bypass (`1` = allow custom/compressed .rpf files).
pub(crate) const CUSTOM_RPF_ENV: &str = "SANGRIAVI_CUSTOM_RPF";

struct OwnedSite {
    what: &'static str,
    rva: usize,
    expect: Vec<u8>,
    new: Vec<u8>,
}

/// Active OptiSIX settings (only safe, SangriaVI-compatible keys).
/// Risky keys (`TextureReduction`, `RenderScale`, `DisableSubsurfaceScattering`,
/// `DisableReflectionMap`, `DisableLocalExposure`, `Fullbright`, `DisableRayTracing`,
/// `DisableSkyDome`, `DiskCache`) are intentionally excluded here to prevent mission breaks,
/// black faces/cars, exposure bugs, or conflicts with SangriaVI's own levers.
#[derive(Debug, Default, Clone, PartialEq, Eq)]
pub(crate) struct OptiSixConfig {
    pub(crate) custom_rpf: bool,
    pub(crate) disable_main_shadows: bool,
    pub(crate) sun_reduction: u8, // 0=original, 1=2.0 (soft sun), 2=0.01
    pub(crate) disable_world_contact_shadows: bool,
    pub(crate) disable_ped_contact_shadows: bool,
    pub(crate) disable_local_light_shadows: bool,
    pub(crate) disable_grass_shadows: bool,
    pub(crate) disable_ssr: bool,
    pub(crate) disable_mirrors: bool,
    pub(crate) disable_trails: bool,
    pub(crate) disable_clouds: bool,
    pub(crate) disable_motion_blur: bool,
    pub(crate) disable_bloom: bool,
    pub(crate) disable_lens_flares: bool,
    pub(crate) disable_light_coronas: bool,
    pub(crate) disable_aim_vignette: bool,
    pub(crate) disable_heat_haze: bool,
    pub(crate) disable_blurred_edges: bool,
    pub(crate) disable_turbulent_distortion: bool,
    pub(crate) disable_puddles: bool,
    pub(crate) disable_water_foam: bool,
    pub(crate) tree_reduction: bool,
    pub(crate) disable_trees: bool,
    pub(crate) disable_grass: bool,
    pub(crate) tessellation_reduction: bool,
    pub(crate) decal_reduction: bool,
    pub(crate) lod_reduction: u8,           // 0=off, 1..=6
    pub(crate) view_distance_reduction: u8, // 0=off, 1..=9
    pub(crate) vehicle_lod_reduction: u8,   // 0=off, 1..=3
    pub(crate) small_object_reduction: u8,  // 0=off, 1..=2
    pub(crate) crowd_density: u8,           // 100=original, 1..=75
    pub(crate) traffic_density: u8,         // 100=original, 1..=75
}

impl OptiSixConfig {
    /// Clean-visual high-FPS preset for 2 GB VRAM / Maxwell GPUs (e.g. GTX 750 Ti).
    /// Keeps main sun shadows, SSR, bloom (exposure chain), and clouds untouched so water
    /// never turns black and daylight stays natural, while cutting ~50%+ draw calls.
    pub(crate) fn ultra() -> Self {
        Self {
            custom_rpf: false,
            disable_main_shadows: false,
            sun_reduction: 0,
            disable_world_contact_shadows: true,
            disable_ped_contact_shadows: true,
            disable_local_light_shadows: true,
            disable_grass_shadows: true,
            disable_ssr: false,
            disable_mirrors: true,
            disable_trails: true,
            disable_clouds: false,
            disable_motion_blur: true,
            disable_bloom: false,
            disable_lens_flares: true,
            disable_light_coronas: true,
            disable_aim_vignette: true,
            disable_heat_haze: true,
            disable_blurred_edges: true,
            disable_turbulent_distortion: true,
            disable_puddles: true,
            disable_water_foam: true,
            tree_reduction: true,
            disable_trees: false,
            disable_grass: false,
            tessellation_reduction: true,
            decal_reduction: true,
            lod_reduction: 1,           // 25% (much sharper nearby trees/buildings than 10%)
            view_distance_reduction: 5, // 200 m (crisp foreground, low draw calls)
            vehicle_lod_reduction: 2,   // 25%
            small_object_reduction: 1,  // cull small objects (<2.0)
            crowd_density: 25,          // 25%
            traffic_density: 25,        // 25%
        }
    }

    /// Extreme 2 GB preset: disables sun shadows (paired with soft SunReduction=1), hides trees & grass,
    /// sets 100 m chunk view distance, 5% LOD, 10% vehicle LOD, 10% population — while keeping bloom
    /// and SSR enabled so water and auto-exposure stay clean.
    pub(crate) fn extreme() -> Self {
        Self {
            disable_main_shadows: true,
            sun_reduction: 1, // 2.0 soft sun so no-shadows doesn't blow out daylight
            disable_trees: true,
            disable_grass: true,
            lod_reduction: 3,           // 5%
            view_distance_reduction: 7, // 100 m
            vehicle_lod_reduction: 3,   // 10%
            small_object_reduction: 2,  // aggressive small-object cull (<4.0)
            crowd_density: 10,          // 10%
            traffic_density: 10,        // 10%
            ..Self::ultra()
        }
    }

    /// Balanced FPS preset: keeps full natural visuals (sun shadows, SSR, bloom, clouds, 50% LOD/pop).
    pub(crate) fn balanced() -> Self {
        Self {
            custom_rpf: false,
            disable_main_shadows: false,
            sun_reduction: 0,
            disable_world_contact_shadows: true,
            disable_ped_contact_shadows: true,
            disable_local_light_shadows: true,
            disable_grass_shadows: true,
            disable_ssr: false,
            disable_mirrors: true,
            disable_trails: true,
            disable_clouds: false,
            disable_motion_blur: true,
            disable_bloom: false,
            disable_lens_flares: true,
            disable_light_coronas: true,
            disable_aim_vignette: true,
            disable_heat_haze: true,
            disable_blurred_edges: true,
            disable_turbulent_distortion: true,
            disable_puddles: true,
            disable_water_foam: false,
            tree_reduction: true,
            disable_trees: false,
            disable_grass: false,
            tessellation_reduction: true,
            decal_reduction: true,
            lod_reduction: 5,           // 50%
            view_distance_reduction: 2, // 750 m
            vehicle_lod_reduction: 1,   // 50%
            small_object_reduction: 1,  // cull small objects
            crowd_density: 50,          // 50%
            traffic_density: 50,        // 50%
        }
    }

    /// Parses an `optisix.ini` file text (ignoring comments and risky keys).
    pub(crate) fn from_ini_str(text: &str) -> Self {
        let mut map = HashMap::<String, u32>::new();
        for raw in text.lines() {
            let line = raw.trim();
            if line.is_empty() || line.starts_with(';') || line.starts_with('#') || line.starts_with('[') {
                continue;
            }
            if let Some((k, v)) = line.split_once('=') {
                let digits: String = v.trim().chars().take_while(|c| c.is_ascii_digit()).collect();
                if let Ok(val) = digits.parse::<u32>() {
                    map.insert(k.trim().to_ascii_lowercase(), val);
                }
            }
        }
        let flag = |k: &str| map.get(k).copied().is_some_and(|v| (1..=255).contains(&v));
        let num = |k: &str, def: u8| map.get(k).copied().map(|v| v.min(255) as u8).unwrap_or(def);

        Self {
            custom_rpf: flag("customrpf"),
            disable_main_shadows: flag("disablemainshadows"),
            sun_reduction: num("sunreduction", 0),
            disable_world_contact_shadows: flag("disableworldcontactshadows"),
            disable_ped_contact_shadows: flag("disablepedcontactshadows"),
            disable_local_light_shadows: flag("disablelocallightshadows"),
            disable_grass_shadows: flag("disablegrassshadows"),
            disable_ssr: flag("disablescreenspacereflections"),
            disable_mirrors: flag("disablemirrors"),
            disable_trails: flag("disabletrails"),
            disable_clouds: flag("disableclouds"),
            disable_motion_blur: flag("disablemotionblur"),
            disable_bloom: flag("disablebloom"),
            disable_lens_flares: flag("disablelensflares"),
            disable_light_coronas: flag("disablelightcoronas"),
            disable_aim_vignette: flag("disableaimvignette"),
            disable_heat_haze: flag("disableheathaze"),
            disable_blurred_edges: flag("disableblurrededges"),
            disable_turbulent_distortion: flag("disableturbulentdistortion"),
            disable_puddles: flag("disablepuddles"),
            disable_water_foam: flag("disablewaterfoam"),
            tree_reduction: flag("treereduction"),
            disable_trees: flag("disabletrees"),
            disable_grass: flag("disablegrass"),
            tessellation_reduction: flag("tessellationreduction"),
            decal_reduction: flag("decalreduction"),
            lod_reduction: num("lodreduction", 0),
            view_distance_reduction: num("viewdistancereduction", 0),
            vehicle_lod_reduction: num("vehiclelodreduction", 0),
            small_object_reduction: num("smallobjectreduction", 0),
            crowd_density: num("crowddensity", 100),
            traffic_density: num("trafficdensity", 100),
        }
    }

    fn stock() -> Self {
        Self {
            crowd_density: 100,
            traffic_density: 100,
            ..Self::default()
        }
    }

    fn is_empty(&self) -> bool {
        *self == Self::stock()
    }
}

fn find_ini_path() -> Option<PathBuf> {
    if let Ok(p) = std::env::var(OPTISIX_INI_ENV) {
        let pb = PathBuf::from(p.trim());
        if pb.is_file() {
            return Some(pb);
        }
    }
    let cwd_ini = Path::new("optisix.ini");
    if cwd_ini.is_file() {
        return Some(cwd_ini.to_path_buf());
    }
    None
}

fn env_bool(var: &str) -> Option<bool> {
    match std::env::var(var).ok()?.trim().to_ascii_lowercase().as_str() {
        "1" | "true" | "on" | "yes" => Some(true),
        "0" | "false" | "off" | "no" => Some(false),
        _ => None,
    }
}

fn env_u8(var: &str) -> Option<u8> {
    std::env::var(var).ok()?.trim().parse::<u8>().ok()
}

fn resolve_config() -> Option<(String, OptiSixConfig)> {
    let mode = std::env::var(OPTISIX_ENV).ok().map(|s| s.trim().to_ascii_lowercase());
    let mut source = String::new();
    let mut cfg = match mode.as_deref() {
        Some("0" | "off" | "false" | "none") => OptiSixConfig::stock(),
        Some("1" | "ultra" | "max") => {
            source.push_str("ultra");
            OptiSixConfig::ultra()
        }
        Some("extreme" | "potato") => {
            source.push_str("extreme");
            OptiSixConfig::extreme()
        }
        Some("balanced" | "medium" | "med") => {
            source.push_str("balanced");
            OptiSixConfig::balanced()
        }
        Some("ini") | None => {
            if let Some(path) = find_ini_path() {
                if let Ok(text) = std::fs::read_to_string(&path) {
                    let parsed = OptiSixConfig::from_ini_str(&text);
                    if !parsed.is_empty() {
                        source.push_str(&format!("ini:{}", path.display()));
                        parsed
                    } else {
                        OptiSixConfig::stock()
                    }
                } else {
                    OptiSixConfig::stock()
                }
            } else {
                OptiSixConfig::stock()
            }
        }
        Some(other) => {
            tracing::warn!(
                mode = other,
                "unknown {} value; expected off|balanced|ultra|extreme|ini",
                OPTISIX_ENV
            );
            OptiSixConfig::stock()
        }
    };

    let mut append_tag = |tag: &str| {
        if !source.is_empty() {
            source.push('+');
        }
        source.push_str(tag);
    };

    if let Some(vd) = env_u8(VIEW_DIST_ENV).filter(|&v| (1..=9).contains(&v)) {
        cfg.view_distance_reduction = vd;
        append_tag(&format!("view_dist={vd}"));
    }
    if let Some(no_sh) = env_bool(NO_MAIN_SHADOWS_ENV) {
        cfg.disable_main_shadows = no_sh;
        if no_sh && cfg.sun_reduction == 0 {
            // Pair no-main-shadows with soft sun (2.0 instead of 14.75) so daylight stays natural.
            cfg.sun_reduction = 1;
        }
        append_tag(if no_sh { "no_shadows+soft_sun" } else { "shadows_on" });
    }
    if let Some(sr) = env_u8(SUN_REDUCTION_ENV).filter(|&v| v <= 2) {
        cfg.sun_reduction = sr;
        append_tag(&format!("sun={sr}"));
    }
    if let Some(nt) = env_bool(NO_TREES_ENV) {
        cfg.disable_trees = nt;
        if nt {
            append_tag("no_trees");
        }
    }
    if let Some(ng) = env_bool(NO_GRASS_ENV) {
        cfg.disable_grass = ng;
        if ng {
            append_tag("no_grass");
        }
    }
    if let Some(pop) = env_u8(POP_DENSITY_ENV).filter(|&v| (1..=100).contains(&v)) {
        cfg.crowd_density = pop;
        cfg.traffic_density = pop;
        append_tag(&format!("pop={pop}%"));
    }
    if let Some(rpf) = env_bool(CUSTOM_RPF_ENV) {
        cfg.custom_rpf = rpf;
        if rpf {
            append_tag("custom_rpf9");
        }
    }

    if cfg.is_empty() {
        None
    } else {
        Some((source, cfg))
    }
}

fn rip_rel32(target_rva: usize, next_ip_rva: usize) -> [u8; 4] {
    ((target_rva as isize - next_ip_rva as isize) as i32).to_le_bytes()
}

fn build_patches(cfg: &OptiSixConfig) -> Vec<OwnedSite> {
    let mut out = Vec::new();
    let mut push = |what: &'static str, rva: usize, expect: &[u8], new: &[u8]| {
        debug_assert_eq!(expect.len(), new.len(), "length mismatch in {what}");
        out.push(OwnedSite {
            what,
            rva,
            expect: expect.to_vec(),
            new: new.to_vec(),
        });
    };

    const FMADD_OPACITY: [u8; 5] = [0xc4, 0xe2, 0x79, 0xa9, 0xd1];
    const ZERO_XMM2: [u8; 5] = [0xc5, 0xe8, 0x57, 0xd2, 0x90];
    const ZERO_EAX: [u8; 6] = [0x31, 0xc0, 0x0f, 0x1f, 0x40, 0x00];
    const ZERO_ECX: [u8; 6] = [0x31, 0xc9, 0x0f, 0x1f, 0x40, 0x00];
    const NOP5: [u8; 5] = [0x0f, 0x1f, 0x44, 0x00, 0x00];

    // RPF9 signature verifier bypass (from bink2rpf.py, MIT): mov al, 1; ret
    if cfg.custom_rpf {
        let expect = [0x56, 0x48, 0x83, 0xec, 0x20, 0x83, 0x39, 0x02, 0x48, 0x89, 0xce, 0x72, 0x01, 0xcc];
        let mut new = expect;
        new[0] = 0xb0;
        new[1] = 0x01;
        new[2] = 0xc3;
        push("optisix: CustomRPF9Bypass", 0x28CE530, &expect, &new);
    }

    if cfg.disable_main_shadows {
        push("optisix: DisableMainShadows", 0x146E4C9, &[0x41, 0x80, 0xe0, 0x01], &[0x41, 0x80, 0xe0, 0x00]);
    }

    // SunReduction: 1 = 2.0 (soft sun, prevents blowout when main shadows are off), 2 = 0.01
    if let Some(const_rva) = match cfg.sun_reduction {
        1 => Some(0x5FC2B38usize),
        2 => Some(0x6159EF4),
        _ => None,
    } {
        let sites: [(&'static str, usize, [u8; 8]); 2] = [
            (
                "optisix: SunReduction (1)",
                0x52A95F7,
                [0xc5, 0xfa, 0x59, 0x05, 0x4d, 0xf7, 0x89, 0x05],
            ),
            (
                "optisix: SunReduction (2)",
                0xBB6B1C,
                [0xc5, 0xfa, 0x10, 0x0d, 0x28, 0x22, 0xf9, 0x09],
            ),
        ];
        for (what, rva, expect) in sites {
            let mut new = expect;
            let disp = rip_rel32(const_rva, rva + 8);
            new[4..8].copy_from_slice(&disp);
            push(what, rva, &expect, &new);
        }
    }

    if cfg.disable_world_contact_shadows {
        push("optisix: DisableWorldContactShadows (1)", 0x5AD0BC5, &FMADD_OPACITY, &ZERO_XMM2);
        push("optisix: DisableWorldContactShadows (2)", 0x5AD0C2E, &FMADD_OPACITY, &ZERO_XMM2);
        push("optisix: DisableWorldContactShadows (3)", 0x5AD0C97, &FMADD_OPACITY, &ZERO_XMM2);
    }
    if cfg.disable_ped_contact_shadows {
        push("optisix: DisablePedContactShadows", 0x5AD0D00, &FMADD_OPACITY, &ZERO_XMM2);
    }
    if cfg.disable_local_light_shadows {
        push("optisix: DisableLocalLightShadows (1)", 0x16C8A1A, &[0x74, 0x17], &[0xeb, 0x17]);
        push("optisix: DisableLocalLightShadows (2)", 0x16C8A70, &[0x45, 0x84, 0xff], &[0x45, 0x31, 0xff]);
        push(
            "optisix: DisableLocalLightShadows (3)",
            0x3E280E,
            &[0x48, 0x85, 0xc9, 0x74, 0x2b],
            &[0x31, 0xc9, 0x90, 0x74, 0x2b],
        );
    }
    if cfg.disable_grass_shadows {
        push("optisix: DisableGrassShadows", 0x22436F4, &[0x8b, 0x8e, 0x54, 0x01, 0x00, 0x00], &ZERO_ECX);
    }
    if cfg.disable_ssr {
        push(
            "optisix: DisableScreenSpaceReflections (pass)",
            0x359653A,
            &[0x0f, 0x85, 0x7b, 0x10, 0x00, 0x00],
            &[0x90, 0xe9, 0x7b, 0x10, 0x00, 0x00],
        );
        push(
            "optisix: DisableScreenSpaceReflections (denoiser)",
            0x4D57CD,
            &[0x0f, 0x85, 0x94, 0x00, 0x00, 0x00],
            &[0x90, 0xe9, 0x94, 0x00, 0x00, 0x00],
        );
    }
    if cfg.disable_mirrors {
        push("optisix: DisableMirrors", 0x329B6F0, &[0x48, 0x83, 0xec, 0x28], &[0xc3, 0x83, 0xec, 0x28]);
    }
    if cfg.disable_trails {
        push("optisix: DisableTrails", 0x200F6C0, &[0x48, 0x83, 0xec, 0x28], &[0xc3, 0x83, 0xec, 0x28]);
    }
    if cfg.disable_clouds {
        push("optisix: DisableClouds", 0x12592CD, &[0xe8, 0x4e, 0x26, 0x02, 0x02], &NOP5);
    }
    if cfg.disable_motion_blur {
        push("optisix: DisableMotionBlur", 0x88DC60, &[0x48, 0x83, 0xec, 0x28], &[0x31, 0xc0, 0xc3, 0x28]);
    }
    if cfg.disable_bloom {
        push("optisix: DisableBloom (down)", 0x17BF400, &[0xe8, 0xbb, 0x33, 0x12, 0x01], &NOP5);
        push("optisix: DisableBloom (up)", 0x17BF4C1, &[0xe8, 0xda, 0x47, 0x12, 0x01], &NOP5);
    }
    if cfg.disable_lens_flares {
        push(
            "optisix: DisableLensFlares (sun)",
            0x28F5D1E,
            &[0x0f, 0x84, 0x9d, 0x00, 0x00, 0x00],
            &[0x90, 0xe9, 0x9d, 0x00, 0x00, 0x00],
        );
        push(
            "optisix: DisableLensFlares (screen)",
            0x28F699B,
            &[0x0f, 0x85, 0x82, 0x16, 0x00, 0x00],
            &[0x90, 0xe9, 0x82, 0x16, 0x00, 0x00],
        );
    }
    if cfg.disable_light_coronas {
        push("optisix: DisableLightCoronas", 0x146C320, &[0x55, 0x41, 0x57, 0x41, 0x56], &[0xc3, 0x41, 0x57, 0x41, 0x56]);
    }
    if cfg.disable_aim_vignette {
        push(
            "optisix: DisableAimVignette (aim)",
            0x496AAF,
            &[0x80, 0x3d, 0xf6, 0x0f, 0x70, 0x07, 0x01, 0x75, 0x27],
            &[0x80, 0x3d, 0xf6, 0x0f, 0x70, 0x07, 0x01, 0xeb, 0x27],
        );
        push(
            "optisix: DisableAimVignette (fast)",
            0x496B47,
            &[0xa8, 0x40, 0x0f, 0x94, 0xc1, 0x08, 0xd9, 0xf6, 0xc1, 0x01, 0x75, 0x43],
            &[0xa8, 0x40, 0x0f, 0x94, 0xc1, 0x08, 0xd9, 0xf6, 0xc1, 0x01, 0xeb, 0x43],
        );
    }
    if cfg.disable_heat_haze {
        push(
            "optisix: DisableHeatHaze",
            0x17BDEA7,
            &[0x0f, 0x84, 0x0f, 0x01, 0x00, 0x00],
            &[0x90, 0xe9, 0x0f, 0x01, 0x00, 0x00],
        );
    }
    if cfg.disable_blurred_edges {
        push("optisix: DisableBlurredEdges", 0x17C1354, &[0x74, 0x48], &[0xeb, 0x48]);
    }
    if cfg.disable_turbulent_distortion {
        push("optisix: DisableTurbulentDistortion", 0x290A3C3, &[0x74, 0x3c], &[0xeb, 0x3c]);
    }
    if cfg.disable_puddles {
        push(
            "optisix: DisablePuddles",
            0x328EF62,
            &[0x0f, 0x84, 0x29, 0x05, 0x00, 0x00],
            &[0x90, 0xe9, 0x29, 0x05, 0x00, 0x00],
        );
    }
    if cfg.disable_water_foam {
        push(
            "optisix: DisableWaterFoam (compute)",
            0xD30DE7,
            &[0x0f, 0x85, 0xfe, 0x01, 0x00, 0x00],
            &[0x90, 0xe9, 0xfe, 0x01, 0x00, 0x00],
        );
        push(
            "optisix: DisableWaterFoam (draw)",
            0xD9FAA2,
            &[0x0f, 0x85, 0xa2, 0x04, 0x00, 0x00],
            &[0x90, 0xe9, 0xa2, 0x04, 0x00, 0x00],
        );
    }
    if cfg.tree_reduction {
        push("optisix: TreeReduction (1)", 0x22436FF, &[0x8b, 0x8e, 0x78, 0x01, 0x00, 0x00], &ZERO_ECX);
        push("optisix: TreeReduction (2)", 0x2243715, &[0x8b, 0x8e, 0x78, 0x01, 0x00, 0x00], &ZERO_ECX);
        push("optisix: TreeReduction (tess)", 0x22436E9, &[0x8a, 0x8e, 0x7c, 0x01, 0x00, 0x00], &ZERO_ECX);
    }
    if cfg.disable_trees {
        push(
            "optisix: DisableTrees",
            0x1374FB,
            &[0x0f, 0x84, 0x35, 0x02, 0x00, 0x00],
            &[0xe9, 0x1d, 0x00, 0x00, 0x00, 0x90],
        );
    }
    if cfg.disable_grass {
        push("optisix: DisableGrass", 0x137543, &[0x74, 0x1f], &[0xeb, 0x1f]);
    }
    if cfg.tessellation_reduction {
        push("optisix: TessellationReduction", 0x2243738, &[0x8b, 0x8e, 0x80, 0x00, 0x00, 0x00], &ZERO_ECX);
    }
    if cfg.decal_reduction {
        push("optisix: DecalReduction", 0x2243639, &[0x8b, 0x86, 0xb0, 0x00, 0x00, 0x00], &ZERO_EAX);
    }

    // LODReduction: 1=25%, 2=10%, 3=5%, 4=2%, 5=50%, 6=75%
    if let Some(const_rva) = match cfg.lod_reduction {
        1 => Some(0x6159CA4usize),
        2 => Some(0x5FC7020),
        3 => Some(0x6159B18),
        4 => Some(0x614F7D0),
        5 => Some(0x5FC6EDC),
        6 => Some(0x6159B04),
        _ => None,
    } {
        const LOD_RVA: usize = 0x3E573E6;
        let expect = [
            0xe8, 0x75, 0x80, 0x60, 0xfc, 0x48, 0x8b, 0x05, 0x0e, 0x5b, 0x1d, 0x06, 0xc5, 0xf8, 0x28, 0xf8,
        ];
        let mut new = Vec::with_capacity(16);
        new.extend_from_slice(&[0xc5, 0xfa, 0x10, 0x3d]);
        new.extend_from_slice(&rip_rel32(const_rva, LOD_RVA + 8));
        new.extend_from_slice(&[0x48, 0x8b, 0x05]);
        new.extend_from_slice(&rip_rel32(0xA02CF00, LOD_RVA + 15));
        new.push(0x90);
        push("optisix: LODReduction", LOD_RVA, &expect, &new);
    }

    // SmallObjectReduction: 1=2.0, 2=4.0
    if let Some(const_rva) = match cfg.small_object_reduction {
        1 => Some(0x5FC2B38usize),
        2 => Some(0x5FC6F88),
        _ => None,
    } {
        const CULL_RVA: usize = 0x2243651;
        let expect = [0xc5, 0xfa, 0x10, 0x86, 0x0c, 0x01, 0x00, 0x00];
        let mut new = vec![0xc5, 0xfa, 0x10, 0x05];
        new.extend_from_slice(&rip_rel32(const_rva, CULL_RVA + 8));
        push("optisix: SmallObjectReduction", CULL_RVA, &expect, &new);
    }

    // VehicleLODReduction: 1=-0.5 (50%), 2=-0.75 (25%), 3=-0.9 (10%)
    if let Some(const_rva) = match cfg.vehicle_lod_reduction {
        1 => Some(0x5FC6F08usize),
        2 => Some(0x615D78C),
        3 => Some(0x615D180),
        _ => None,
    } {
        const VEH_RVA: usize = 0x2243720;
        let expect = [0xc5, 0xfa, 0x10, 0x86, 0x84, 0x01, 0x00, 0x00];
        let mut new = vec![0xc5, 0xfa, 0x10, 0x05];
        new.extend_from_slice(&rip_rel32(const_rva, VEH_RVA + 8));
        push("optisix: VehicleLODReduction", VEH_RVA, &expect, &new);
    }

    // ViewDistanceReduction: 1=1000m .. 9=25m
    if let Some(const_rva) = match cfg.view_distance_reduction {
        1 => Some(0x6159C28usize),
        2 => Some(0x615F040),
        3 => Some(0x615A2D4),
        4 => Some(0x6159E20),
        5 => Some(0x6159FE4),
        6 => Some(0x615A7EC),
        7 => Some(0x6159C58),
        8 => Some(0x6159C64),
        9 => Some(0x615A7F8),
        _ => None,
    } {
        const FAR_RVA: usize = 0x1BCD9B0;
        let expect: [u8; 64] = [
            0xc5, 0xfa, 0x10, 0x05, 0x4c, 0xc8, 0xf7, 0x08, 0xc5, 0xf0, 0x57, 0xc9, 0xc5, 0xf8, 0x2e, 0xc1,
            0x76, 0x12, 0x0f, 0xb7, 0x81, 0xa4, 0x00, 0x00, 0x00, 0x83, 0xe0, 0x02, 0x75, 0x06, 0xc5, 0xfa,
            0x11, 0x41, 0x58, 0xc3, 0xc5, 0xfa, 0x10, 0x41, 0x58, 0xc5, 0xf8, 0x2e, 0xc1, 0x77, 0xef, 0xc5,
            0xfa, 0x10, 0x05, 0x9d, 0xd6, 0x58, 0x04, 0xeb, 0xe5, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc,
        ];
        let mut new = Vec::with_capacity(64);
        new.extend_from_slice(&[
            0xc5, 0xfa, 0x10, 0x05, 0x4c, 0xc8, 0xf7, 0x08, 0xc5, 0xf0, 0x57, 0xc9, 0xc5, 0xf8, 0x2e, 0xc1,
            0x76, 0x09, 0xf6, 0x81, 0xa4, 0x00, 0x00, 0x00, 0x02, 0x74, 0x13, 0xc5, 0xfa, 0x10, 0x41, 0x58,
            0xc5, 0xf8, 0x2e, 0xc1, 0x77, 0x08, 0xc5, 0xfa, 0x10, 0x05,
        ]);
        new.extend_from_slice(&rip_rel32(0x615B084, FAR_RVA + 46));
        new.extend_from_slice(&[0xc5, 0xfa, 0x5d, 0x05]);
        new.extend_from_slice(&rip_rel32(const_rva, FAR_RVA + 54));
        new.extend_from_slice(&[0xc5, 0xfa, 0x11, 0x41, 0x58, 0xc3]);
        while new.len() < expect.len() {
            new.push(0xcc);
        }
        push("optisix: ViewDistanceReduction", FAR_RVA, &expect, &new);
    }

    // Population density helper (rounded up to 10/25/50/75; >75 or 0 = original)
    let density_const = |pct: u8| -> Option<usize> {
        match pct {
            1..=10 => Some(0x5FC7020),
            11..=25 => Some(0x6159CA4),
            26..=50 => Some(0x5FC6EDC),
            51..=75 => Some(0x6159B04),
            _ => None,
        }
    };
    const DENSITY_RET: [u8; 9] = [0xc3, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc, 0xcc];
    if let Some(const_rva) = density_const(cfg.crowd_density) {
        for (what, rva) in [
            ("optisix: CrowdDensity (ambient)", 0x4ED4F10usize),
            ("optisix: CrowdDensity (scenario)", 0xE9F50usize),
        ] {
            let mut new = vec![0xc5, 0xfa, 0x59, 0x05];
            new.extend_from_slice(&rip_rel32(const_rva, rva + 8));
            new.push(0xc3);
            push(what, rva, &DENSITY_RET, &new);
        }
    }
    if let Some(const_rva) = density_const(cfg.traffic_density) {
        const ROAD_TAIL: usize = 0x513F350;
        let mut new = vec![0xc5, 0xfa, 0x59, 0x05];
        new.extend_from_slice(&rip_rel32(const_rva, ROAD_TAIL + 8));
        new.push(0xc3);
        push("optisix: TrafficDensity (road)", ROAD_TAIL, &DENSITY_RET, &new);

        const PARKED_RVA: usize = 0x4F566C8;
        let mut parked_new = vec![0xe9];
        parked_new.extend_from_slice(&rip_rel32(ROAD_TAIL, PARKED_RVA + 5));
        push(
            "optisix: TrafficDensity (parked)",
            PARKED_RVA,
            &[0xc3, 0xcc, 0xcc, 0xcc, 0xcc],
            &parked_new,
        );
    }

    out
}

/// Applies native OptiSIX graphics/draw-call/RPF9 patches to the mapped 1.0.2.1 title executable at `base`.
///
/// # Safety
/// `base` must be the mapped title executable verified against `hash`, before any title code runs.
pub(crate) unsafe fn apply_optisix(base: usize, hash: &blake3::Hash) -> usize {
    if !hooks::is_build_1_0_2_1(hash) {
        return 0;
    }
    let Some((source, cfg)) = resolve_config() else {
        return 0;
    };
    let sites = build_patches(&cfg);
    let mut applied = 0usize;
    for site in &sites {
        let p = Patch {
            what: site.what,
            rva: site.rva,
            expect: &site.expect,
            new: &site.new,
        };
        // SAFETY: forwarded from caller's contract.
        if unsafe { hooks::apply(base, &p) } {
            applied += 1;
        }
    }
    tracing::info!(
        source = %source,
        applied,
        total = sites.len(),
        "OptiSIX native draw-call/graphics patches applied ({})",
        OPTISIX_ENV
    );
    applied
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn all_presets_and_rpf9_patch_lengths_match() {
        let mut extreme_rpf = OptiSixConfig::extreme();
        extreme_rpf.custom_rpf = true;
        for cfg in [OptiSixConfig::balanced(), OptiSixConfig::ultra(), extreme_rpf] {
            let patches = build_patches(&cfg);
            assert!(!patches.is_empty());
            for p in &patches {
                assert_eq!(p.expect.len(), p.new.len(), "mismatch on {}", p.what);
            }
        }
    }

    #[test]
    fn ini_parser_reads_safe_keys_and_ignores_comments() {
        let sample = r#"
; comment
[Shadows]
DisableMainShadows=1
DisableGrassShadows=0
[Lighting]
SunReduction=1
[LOD]
ViewDistanceReduction=4
LODReduction=2
[Population]
CrowdDensity=25
TrafficDensity=50
"#;
        let cfg = OptiSixConfig::from_ini_str(sample);
        assert!(cfg.disable_main_shadows);
        assert_eq!(cfg.sun_reduction, 1);
        assert!(!cfg.disable_grass_shadows);
        assert_eq!(cfg.view_distance_reduction, 4);
        assert_eq!(cfg.lod_reduction, 2);
        assert_eq!(cfg.crowd_density, 25);
        assert_eq!(cfg.traffic_density, 50);
    }
}
