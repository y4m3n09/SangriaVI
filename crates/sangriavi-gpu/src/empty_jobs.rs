//! Ported from 2archiver/Shiraz (`172bf1d79b` + `e01bab1f45`, GPL-3.0-or-later):
//! What the game's rays hit is shaded by one small indirect compute dispatch per
//! material. On a card without ray tracing (`SANGRIAVI_BVH_MISS=1` / no RT),
//! every ray misses, yet the title still walks through hundreds of material
//! dispatches every frame with `(0, 0, 0)` thread groups at every resolution.
//!
//! Nothing here assumes a job is empty: the GPU itself is asked. Periodically,
//! the 3 indirect dispatch group counts (`12` bytes) are copied to a persistent
//! mapped readback buffer. Only jobs confirmed empty `SURE` consecutive times
//! over at least `FOR` seconds are skipped, and they continue to be sampled.
//! If any skipped job ever reports non-zero work, all jobs are immediately
//! re-enabled with exponential backoff.
//!
//! `SANGRIAVI_EMPTY_JOBS=0` disables this optimization completely.
use std::collections::HashMap;
use std::sync::atomic::{AtomicUsize, Ordering::Relaxed};
use std::sync::{Mutex, OnceLock, PoisonError};
use std::time::{Duration, Instant};

/// `GenerateShaderBinOffsets`: what follows it in a list are the material shading jobs.
pub(crate) const BINS: u64 = 0x8DD8_D739_047F_E557;

/// Fog, clouds and lamps also come in a row; they may be empty in one spot and
/// active around the next corner, so they are never skipped.
const FOG: [u64; 64] = [
    0x0184_869D_6E47_E5FA, 0x037B_A4FA_5AEC_BF89, 0x0679_6B9A_23B4_A7B1, 0x0A4E_CA09_CAD1_51C0,
    0x0D6E_8AC9_3CCE_A91B, 0x13F1_8B27_1BFD_ACA6, 0x1AC5_F634_86C4_698B, 0x20AB_5EA4_4CAD_8DCA,
    0x26CF_79A8_14C4_A7C8, 0x2862_E80A_E0BF_BD1F, 0x2D1A_812E_23C2_B70F, 0x2DC1_A067_9103_6E46,
    0x481D_8CAA_494C_661C, 0x4A88_A973_2B2F_30C4, 0x4C97_C2AC_777E_BC3C, 0x4C9C_D93D_98B9_347F,
    0x4FED_4BF6_248D_BEA2, 0x5429_17A7_B1AF_4DCD, 0x5B91_9F37_8A79_B1A1, 0x5D31_643F_FCD8_4085,
    0x5E19_7CE9_5DA2_D6AD, 0x6697_DFF1_5287_E544, 0x7398_DF71_D31F_C190, 0x756F_A3F4_E4B4_E935,
    0x776D_835D_A5FF_A646, 0x782E_8E19_CFA2_1CE1, 0x7A07_1F90_6F98_311B, 0x7C14_19B5_888B_6D38,
    0x84EA_FA50_504B_C9EF, 0x85F8_E9AB_A7FD_E2A6, 0x87DF_9971_1607_DD60, 0x8A7B_6807_6089_F7A8,
    0x8BBC_BDA6_008E_AA37, 0x8D08_99CE_5FCF_72A7, 0x90F6_6A7C_E8CD_6085, 0x915E_D81E_A580_A276,
    0x919B_AFE0_17D5_9512, 0x9523_3550_C259_A69E, 0x962A_7CFC_5520_CF4F, 0x9C15_F00B_C280_65F6,
    0x9C66_37EF_8C1F_1D96, 0xA764_02B7_1586_13CF, 0xA998_3F75_E1E9_74A1, 0xAB8B_D5A9_904B_AF76,
    0xB307_7D23_EAFF_71B8, 0xB461_7349_31C9_23ED, 0xB493_9788_E50C_1ED7, 0xB90A_D53E_A8B0_86B0,
    0xBBA9_0B2F_0FF2_EADA, 0xBC6C_A78D_5425_C179, 0xC331_4946_6B53_52ED, 0xC5C4_A7E3_1B5A_A399,
    0xC7FE_CCAE_4E01_E454, 0xCE30_CB33_0EF3_4306, 0xD193_4235_B4C1_A802, 0xDAFA_EDF3_B3CF_3C09,
    0xDB18_772F_FF8E_2C62, 0xDD1A_1A81_67AE_636E, 0xDF3A_EF23_E6DF_0B24, 0xE500_8781_A83E_9E6D,
    0xE510_F34F_4E2A_BADB, 0xE71C_92F2_A86C_8760, 0xEDE5_9E0C_382B_D4D9, 0xFB25_1BDC_3C45_0BD3,
];

/// Different programs in a row that identify a material shading sequence:
/// behind `BINS`, and in a standalone command list.
const LONG: [usize; 2] = [16, 96];
/// Maximum byte distance between consecutive indirect argument addresses in a row.
const NEAR: u64 = 0x1_0000;

/// Maximum tracked jobs; each gets a 16-byte slot in the readback buffer.
const MOST: usize = 4096;
pub(crate) const BYTES: u64 = 16 * MOST as u64;
const NOT_YET: u32 = u32::MAX;
const LOST: Duration = Duration::from_secs(3);

const SURE: u32 = 6;
const FOR: Duration = Duration::from_secs(2);
const BUSY: Duration = Duration::from_secs(60);
const PAUSE: Duration = Duration::from_secs(30);
const RATE: f32 = 400.0;
const BURST: f32 = 48.0;
const AGAIN: [u64; 2] = [5, 37];
const EVERY: Duration = Duration::from_secs(30);

/// Per-command-list tracker for material shading rows.
#[derive(Default)]
pub(crate) struct Row {
    behind_bins: bool,
    last: u64,
    seen: Vec<u64>,
    long: bool,
    waited: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub(crate) struct Answer {
    pub(crate) skip: bool,
    pub(crate) look: Option<u64>,
    pub(crate) wait: bool,
}

struct Job {
    slot: u32,
    of_a_row: bool,
    came: u64,
    next: u64,
    asked: Option<Instant>,
    empty: u32,
    since: Option<Instant>,
    busy: Option<Instant>,
}

#[derive(Default)]
struct Jobs {
    all: HashMap<u64, Job>,
    pause: Option<Instant>,
    alarms: u32,
    questions: f32,
    filled: Option<Instant>,
    said: Option<Instant>,
    left_out: u64,
    ran: u64,
    longest: [usize; 2],
}

static JOBS: Mutex<Option<Jobs>> = Mutex::new(None);
static WORDS: AtomicUsize = AtomicUsize::new(0);

pub(crate) fn on() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| {
        let enabled = std::env::var_os("SANGRIAVI_EMPTY_JOBS").is_none_or(|v| v != "0");
        if enabled {
            tracing::info!("empty jobs: skipping GPU-confirmed empty RT material dispatches (Shiraz 172bf1d79b; SANGRIAVI_EMPTY_JOBS=0 disables)");
        }
        enabled
    })
}

/// # Safety
/// `words` must point to `BYTES` of persistently mapped readback memory valid for the process lifetime.
pub(crate) unsafe fn give(words: *mut u32) {
    WORDS.store(words as usize, Relaxed);
}

impl Row {
    pub(crate) fn bins(&mut self) {
        *self = Row { behind_bins: true, ..Row::default() };
    }

    fn next(&mut self, key: u64, at: u64) -> Vec<u64> {
        if self.last == 0 || at.abs_diff(self.last) > NEAR {
            (self.long, self.waited) = (false, false);
            self.seen.clear();
        }
        self.last = at;
        if self.long {
            return vec![key];
        }
        if !self.seen.contains(&key) {
            self.seen.push(key);
        }
        self.long = self.seen.len() >= LONG[usize::from(!self.behind_bins)];
        if self.long { std::mem::take(&mut self.seen) } else { Vec::new() }
    }
}

pub(crate) fn ask(row: &mut Row, key: u64, at: u64) -> Answer {
    let words = WORDS.load(Relaxed) as *mut u32;
    if words.is_null() || !on() || FOG.binary_search(&key).is_ok() {
        return Answer::default();
    }
    let mut jobs = JOBS.lock().unwrap_or_else(PoisonError::into_inner);
    let jobs = jobs.get_or_insert_default();
    // SAFETY: `give`'s contract guarantees `BYTES` of valid mapped memory.
    let answer = unsafe { jobs.ask(row, key, at, Instant::now(), words) };
    if let Some(line) = jobs.line(Instant::now()) {
        tracing::info!("{line}");
    }
    answer
}

impl Jobs {
    /// # Safety
    /// `words` as in [`give`].
    unsafe fn ask(&mut self, row: &mut Row, key: u64, at: u64, now: Instant, words: *mut u32) -> Answer {
        let found = row.next(key, at);
        let kind = usize::from(!row.behind_bins);
        self.longest[kind] = self.longest[kind].max(row.seen.len()).max(found.len());
        for k in found {
            let slot = self.all.len() as u32;
            if slot < MOST as u32 || self.all.contains_key(&k) {
                self.all
                    .entry(k)
                    .or_insert(Job {
                        slot,
                        of_a_row: true,
                        came: 0,
                        next: 0,
                        asked: None,
                        empty: 0,
                        since: None,
                        busy: None,
                    })
                    .of_a_row = true;
            }
        }
        let Some(job) = self.all.get_mut(&key).filter(|j| j.of_a_row) else {
            return Answer::default();
        };
        job.came += 1;
        // SAFETY: slot < MOST, 4 u32s per slot.
        let place = unsafe { words.add(4 * job.slot as usize) };
        let mut alarm = false;
        if let Some(asked) = job.asked {
            // SAFETY: volatile reads from GPU-written readback memory.
            let said = [0, 1, 2].map(|i| unsafe { place.add(i).read_volatile() });
            if !said.contains(&NOT_YET) {
                job.asked = None;
                if said.contains(&0) {
                    job.empty += 1;
                    job.since.get_or_insert(asked);
                } else {
                    alarm = job.sure(now);
                    (job.empty, job.since, job.busy) = (0, None, Some(now));
                }
            } else if now.saturating_duration_since(asked) > LOST {
                job.asked = None;
            }
        }
        let skip = job.sure(now) && self.pause.is_none_or(|until| now >= until);
        let filled = self.filled.replace(now).unwrap_or(now);
        self.questions = (self.questions + RATE * now.saturating_duration_since(filled).as_secs_f32()).min(BURST);
        let price = if skip { 2.0 } else { 1.0 };
        let look = job.asked.is_none() && job.came >= job.next && self.questions >= price;
        let slot = job.slot;
        if look {
            self.questions -= price;
            job.asked = Some(now);
            job.next = job.came + AGAIN[usize::from(skip)];
            // SAFETY: sentinel write before GPU copy.
            (0..3).for_each(|i| unsafe { place.add(i).write_volatile(NOT_YET) });
        }
        if alarm {
            self.pause = Some(now + PAUSE * 2u32.pow(self.alarms.min(6)));
            self.alarms += 1;
            self.all.values_mut().for_each(|j| (j.empty, j.since) = (0, None));
            tracing::warn!(
                "empty jobs: {key:016x} was left out and has work now: all run again (alarm #{})",
                self.alarms
            );
        }
        let skip = skip && !alarm;
        if skip {
            self.left_out += 1;
        } else {
            self.ran += 1;
        }
        let wait = look && !row.waited;
        row.waited |= look;
        Answer {
            skip,
            look: look.then_some(16 * u64::from(slot)),
            wait,
        }
    }

    fn line(&mut self, now: Instant) -> Option<String> {
        let said = *self.said.get_or_insert(now);
        if now.saturating_duration_since(said) < EVERY {
            return None;
        }
        self.said = Some(now);
        let empty = self.all.values().filter(|j| j.sure(now)).count();
        let mut busy: Vec<u64> = self
            .all
            .iter()
            .filter(|(_, j)| j.busy.is_some())
            .map(|(&k, _)| k)
            .collect();
        busy.sort_unstable();
        let first: Vec<String> = busy.iter().take(8).map(|k| format!("{k:016x}")).collect();
        let [behind, alone] = self.longest;
        Some(format!(
            "empty jobs: {} tracked (longest row: {behind} behind bins, {alone} alone); {empty} confirmed empty, {} busy [{}]; in {} s: {} skipped, {} ran; alarms {} (SANGRIAVI_EMPTY_JOBS=0 disables)",
            self.all.len(),
            busy.len(),
            first.join(" "),
            now.saturating_duration_since(said).as_secs(),
            std::mem::take(&mut self.left_out),
            std::mem::take(&mut self.ran),
            self.alarms,
        ))
    }
}

impl Job {
    fn sure(&self, now: Instant) -> bool {
        let long = self.since.is_some_and(|s| now.saturating_duration_since(s) >= FOR);
        self.empty >= SURE && long && self.busy.is_none_or(|b| now.saturating_duration_since(b) >= BUSY)
    }
}
