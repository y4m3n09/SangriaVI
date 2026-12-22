// ===== parche anti-tiron: proteccion y write-watch troceados (windows-sys) =====
use core::ffi::c_void;
use windows_sys::Win32::Foundation::GetLastError;
use windows_sys::Win32::System::Memory::{GetWriteWatch, VirtualProtect};

const UNGUARD_CHUNK_BYTES: usize = 48 * 1024 * 1024;
const WW_QUERY_CHUNK: usize = 4 * 1024 * 1024;
const WW_RETRIES: u32 = 5;
const BIG_SPAN_BYTES: usize = 256 * 1024 * 1024;

pub(crate) unsafe fn protect_in_chunks(
    lpaddress: *const c_void,
    dwsize: usize,
    flnewprotect: u32,
    lpfloldprotect: *mut u32,
) -> i32 {
    if dwsize <= UNGUARD_CHUNK_BYTES {
        return unsafe { VirtualProtect(lpaddress, dwsize, flnewprotect, lpfloldprotect) };
    }
    let base = lpaddress as usize;
    let mut done = 0usize;
    let mut ok: i32 = 0;
    if dwsize >= BIG_SPAN_BYTES {
        std::thread::sleep(std::time::Duration::from_millis(10));
    }
    while done < dwsize {
        let step = core::cmp::min(UNGUARD_CHUNK_BYTES, dwsize - done);
        let mut tries = 0u32;
        loop {
            let mut old = 0u32;
            ok = unsafe { VirtualProtect((base + done) as *const c_void, step, flnewprotect, &mut old) };
            if ok != 0 {
                if done == 0 && !lpfloldprotect.is_null() {
                    unsafe { *lpfloldprotect = old };
                }
                break;
            }
            tries += 1;
            if tries > 4 {
                break;
            }
            std::thread::sleep(std::time::Duration::from_millis(2));
        }
        done += step;
        std::thread::yield_now();
    }
    ok
}

pub(crate) unsafe fn query_write_watch(
    dwflags: u32,
    lpbaseaddress: *const c_void,
    dwregionsize: usize,
    lpaddresses: *mut *mut c_void,
    lpcbcount: *mut usize,
    lpreset: *mut u32,
) -> u32 {
    if dwregionsize <= WW_QUERY_CHUNK {
        return unsafe {
            GetWriteWatch(dwflags, lpbaseaddress, dwregionsize, lpaddresses, lpcbcount, lpreset)
        };
    }
    let cap = unsafe { *lpcbcount };
    let base = lpbaseaddress as usize;
    let mut used = 0usize;
    let mut done = 0usize;
    let mut last_err = 0u32;
    while done < dwregionsize && used < cap {
        let mut step = core::cmp::min(WW_QUERY_CHUNK, dwregionsize - done);
        let mut tries = 0u32;
        loop {
            let mut got = cap - used;
            let mut reset = 0u32;
            let dst = unsafe { lpaddresses.add(used) };
            let rc = unsafe {
                GetWriteWatch(
                    dwflags,
                    (base + done) as *const c_void,
                    step,
                    dst,
                    &mut got,
                    &mut reset,
                )
            };
            if rc == 0 {
                used += got;
                done += step;
                break;
            }
            last_err = unsafe { GetLastError() };
            tries += 1;
            if tries > WW_RETRIES || step <= 64 * 1024 {
                done += step;
                break;
            }
            step = core::cmp::max(step / 2, 64 * 1024);
            std::thread::sleep(std::time::Duration::from_millis(2));
        }
        std::thread::yield_now();
    }
    unsafe { *lpcbcount = used };
    if used > 0 { 0 } else { last_err }
}
