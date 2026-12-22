//! Keeps D3D12 driver background compilation threads ("D3D Background Thread")
//! on the last CPU core at `THREAD_PRIORITY_LOWEST` so shader recompile churn
//! never steals cycles from recording or submission threads.
//!
//! Enabled by default; set `SANGRIAVI_DRIVER_BACKGROUND=0` to disable.

use std::collections::HashSet;
use std::time::Duration;

use windows_sys::Win32::Foundation::{CloseHandle, INVALID_HANDLE_VALUE, LocalFree};
use windows_sys::Win32::System::Diagnostics::ToolHelp::{
    CreateToolhelp32Snapshot, TH32CS_SNAPTHREAD, THREADENTRY32, Thread32First, Thread32Next,
};
use windows_sys::Win32::System::Threading::{
    GetCurrentProcess, GetCurrentProcessId, GetProcessAffinityMask, GetThreadDescription,
    OpenThread, SetThreadAffinityMask, SetThreadPriority, THREAD_PRIORITY_LOWEST,
    THREAD_QUERY_LIMITED_INFORMATION, THREAD_SET_INFORMATION,
};

const NAME: &str = "D3D Background Thread";

/// Spawns a lightweight watcher that pins `"D3D Background Thread"`s to the
/// last CPU core at `THREAD_PRIORITY_LOWEST`. Set `SANGRIAVI_DRIVER_BACKGROUND=0`
/// to leave driver background threads untouched.
pub(crate) fn keep_aside() {
    if std::env::var("SANGRIAVI_DRIVER_BACKGROUND").is_ok_and(|v| v.trim() == "0") {
        tracing::info!("driver threads: left untouched (SANGRIAVI_DRIVER_BACKGROUND=0)");
        return;
    }
    let started = std::thread::Builder::new()
        .name("sangriavi-driver-threads".into())
        .spawn(|| {
            let mask = last_core();
            let mut done: HashSet<u32> = HashSet::new();
            for round in 0u32.. {
                let found = look(mask, &mut done);
                if found > 0 {
                    tracing::info!(
                        found,
                        kept = done.len(),
                        processors = format_args!("{mask:#x}"),
                        "driver threads: runtime background threads pinned to last core at lowest priority"
                    );
                }
                std::thread::sleep(Duration::from_secs(if round < 60 { 2 } else { 15 }));
            }
        });
    if let Err(e) = started {
        tracing::warn!(error = %e, "driver threads: watcher thread not started");
    }
}

/// Affinity mask of the process's last core (highest 2 logical processors),
/// or `0` (priority-only, no affinity pin) when fewer than 8 logical CPUs exist.
fn last_core() -> usize {
    let (mut process, mut system) = (0usize, 0usize);
    // SAFETY: plain query on our own process pseudo-handle.
    if unsafe { GetProcessAffinityMask(GetCurrentProcess(), &mut process, &mut system) } == 0
        || process.count_ones() < 8
    {
        return 0;
    }
    let high = usize::BITS - 1 - process.leading_zeros();
    let below = process & !(1usize << high);
    (1usize << high) | below.checked_ilog2().map_or(0, |b| 1usize << b)
}

fn look(mask: usize, done: &mut HashSet<u32>) -> usize {
    let mut found = 0;
    // SAFETY: ToolHelp snapshot of our own process; all handles closed and descriptions freed.
    unsafe {
        let pid = GetCurrentProcessId();
        let snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
        if snapshot == INVALID_HANDLE_VALUE {
            return 0;
        }
        let mut entry: THREADENTRY32 = std::mem::zeroed();
        entry.dwSize = size_of::<THREADENTRY32>() as u32;
        let mut more = Thread32First(snapshot, &mut entry) != 0;
        while more {
            let id = entry.th32ThreadID;
            if entry.th32OwnerProcessID == pid && !done.contains(&id) {
                let thread = OpenThread(
                    THREAD_SET_INFORMATION | THREAD_QUERY_LIMITED_INFORMATION,
                    0,
                    id,
                );
                if !thread.is_null() {
                    let mut text: *mut u16 = std::ptr::null_mut();
                    if GetThreadDescription(thread, &mut text) >= 0 && !text.is_null() {
                        let len = (0..).take_while(|&i| *text.add(i) != 0).count();
                        let name = String::from_utf16_lossy(std::slice::from_raw_parts(text, len));
                        LocalFree(text.cast());
                        if name.starts_with(NAME) {
                            if mask != 0 {
                                SetThreadAffinityMask(thread, mask);
                            }
                            SetThreadPriority(thread, THREAD_PRIORITY_LOWEST);
                            done.insert(id);
                            found += 1;
                        }
                    }
                    CloseHandle(thread);
                }
            }
            more = Thread32Next(snapshot, &mut entry) != 0;
        }
        CloseHandle(snapshot);
    }
    found
}
