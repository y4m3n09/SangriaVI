//! Contention counters for shared renderer locks: counts how often recording
//! threads wait for a lock and how much time they wait per frame, reported
//! alongside the frame-rate line. Taking an uncontended lock costs only one
//! non-blocking `try_*` check.

use std::sync::atomic::{AtomicU64, Ordering::Relaxed};
use std::sync::{Mutex, MutexGuard, RwLock, RwLockReadGuard, RwLockWriteGuard, TryLockError};
use std::time::Instant;

pub(crate) const VIEWS: usize = 0;

const NAMES: [&str; 1] = ["views"];

/// For each watched lock: [wait count, total nanoseconds waited] since the last report.
static WAITS: [[AtomicU64; 2]; 1] = [[AtomicU64::new(0), AtomicU64::new(0)]];

fn waited(which: usize, since: Instant) {
    WAITS[which][0].fetch_add(1, Relaxed);
    WAITS[which][1].fetch_add(since.elapsed().as_nanos() as u64, Relaxed);
}

/// Takes `mutex`, numbered `which`, counting a wait if another thread holds it.
#[allow(dead_code)]
pub(crate) fn lock<T>(mutex: &Mutex<T>, which: usize) -> MutexGuard<'_, T> {
    match mutex.try_lock() {
        Ok(guard) => guard,
        Err(TryLockError::Poisoned(e)) => e.into_inner(),
        Err(TryLockError::WouldBlock) => {
            let since = Instant::now();
            let guard = mutex.lock().unwrap_or_else(|e| e.into_inner());
            waited(which, since);
            guard
        }
    }
}

/// Takes `lock`, numbered `which`, to read, counting a wait if a writer holds it.
pub(crate) fn read<T>(lock: &RwLock<T>, which: usize) -> RwLockReadGuard<'_, T> {
    match lock.try_read() {
        Ok(guard) => guard,
        Err(TryLockError::Poisoned(e)) => e.into_inner(),
        Err(TryLockError::WouldBlock) => {
            let since = Instant::now();
            let guard = lock.read().unwrap_or_else(|e| e.into_inner());
            waited(which, since);
            guard
        }
    }
}

/// Takes `lock`, numbered `which`, to write, counting a wait if another thread holds it.
pub(crate) fn write<T>(lock: &RwLock<T>, which: usize) -> RwLockWriteGuard<'_, T> {
    match lock.try_write() {
        Ok(guard) => guard,
        Err(TryLockError::Poisoned(e)) => e.into_inner(),
        Err(TryLockError::WouldBlock) => {
            let since = Instant::now();
            let guard = lock.write().unwrap_or_else(|e| e.into_inner());
            waited(which, since);
            guard
        }
    }
}

/// Logs lock waits per frame over `frames` frames if any contention occurred.
#[cfg(windows)]
pub(crate) fn report(frames: f64) {
    let per = |v: u64| v as f64 / frames.max(1.0);
    let mut any = false;
    let said: Vec<String> = NAMES
        .iter()
        .zip(&WAITS)
        .map(|(name, w)| {
            let (n, ns) = (w[0].swap(0, Relaxed), w[1].swap(0, Relaxed));
            if n > 0 {
                any = true;
            }
            format!("{name} {:.0} ({:.2} ms)", per(n), per(ns) / 1e6)
        })
        .collect();
    if any {
        tracing::info!("lock waits a frame (waits, time waited): {}", said.join(", "));
    }
}
