//! Soft minimum process working set so Windows trims background apps before
//! paging out active game memory under RAM pressure.
//!
//! Enabled by default; set `SANGRIAVI_WORKING_SET=0` to disable.

#[cfg(windows)]
use windows_sys::Win32::System::Memory::{
    QUOTA_LIMITS_HARDWS_MAX_DISABLE, QUOTA_LIMITS_HARDWS_MIN_DISABLE, SetProcessWorkingSetSizeEx,
};
#[cfg(windows)]
use windows_sys::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};
#[cfg(windows)]
use windows_sys::Win32::System::Threading::GetCurrentProcess;

#[cfg(windows)]
const GB: u64 = 1 << 30;

/// Raises the process's soft minimum working set to `clamp(total_RAM / 2, 2 GB, 8 GB)`
/// (halving if Windows refuses). Set `SANGRIAVI_WORKING_SET=0` to disable.
#[cfg(windows)]
pub fn keep() {
    if std::env::var("SANGRIAVI_WORKING_SET").is_ok_and(|v| v.trim() == "0") {
        tracing::info!("memory: process working set left at system default (SANGRIAVI_WORKING_SET=0)");
        return;
    }
    let mut status = MEMORYSTATUSEX {
        dwLength: size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    // SAFETY: properly sized MEMORYSTATUSEX structure.
    if unsafe { GlobalMemoryStatusEx(&mut status) } == 0 || status.ullTotalPhys == 0 {
        return;
    }
    let total = status.ullTotalPhys;
    let mut minimum = (total / 2).clamp(2 * GB, 8 * GB);
    while minimum >= GB {
        // SAFETY: current process pseudo-handle; both limits soft.
        let set = unsafe {
            SetProcessWorkingSetSizeEx(
                GetCurrentProcess(),
                minimum as usize,
                total as usize,
                QUOTA_LIMITS_HARDWS_MIN_DISABLE | QUOTA_LIMITS_HARDWS_MAX_DISABLE,
            )
        } != 0;
        if set {
            tracing::info!(
                minimum_gb = format_args!("{:.1}", minimum as f64 / GB as f64),
                pc_gb = format_args!("{:.1}", total as f64 / GB as f64),
                "memory: soft minimum working set raised (SANGRIAVI_WORKING_SET=0 disables)"
            );
            return;
        }
        minimum /= 2;
    }
    tracing::warn!(
        error = %std::io::Error::last_os_error(),
        "memory: soft minimum working set was not raised"
    );
}

#[cfg(not(windows))]
pub fn keep() {}
