fn main() {
    println!("cargo:rustc-link-arg-cdylib=/DELAYLOAD:sangriavi-probe-delayed.dll");
    println!("cargo:rustc-link-lib=delayimp");
}
