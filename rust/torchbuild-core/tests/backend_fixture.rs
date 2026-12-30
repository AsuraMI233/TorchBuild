// Standalone DLL used only to test version rejection and runtime fallback.
#[no_mangle]
pub extern "C" fn tli_talent_budget_abi_version_v1() -> u32 {
    if cfg!(incompatible) { 2 } else { 1 }
}

#[no_mangle]
pub extern "C" fn tli_talent_budget_input_size_v1() -> u32 {
    20
}

#[no_mangle]
pub extern "C" fn tli_talent_budget_output_size_v1() -> u32 {
    12
}

#[no_mangle]
pub extern "C" fn tli_talent_budget_batch_v1(
    _inputs: *const i32,
    _input_count: usize,
    _outputs: *mut i32,
    _output_count: usize,
) -> i32 {
    4
}

#[no_mangle]
pub extern "C" fn tli_damage_abi_version_v1() -> u32 {
    if cfg!(incompatible) { 2 } else { 1 }
}
#[no_mangle]
pub extern "C" fn tli_damage_input_size_v1() -> u32 { 112 }
#[no_mangle]
pub extern "C" fn tli_damage_output_size_v1() -> u32 { 32 }
#[no_mangle]
pub extern "C" fn tli_damage_hit_batch_v1(
    _inputs: *const f64, _input_count: usize, _outputs: *mut f64, _output_count: usize,
) -> i32 { 4 }

#[no_mangle]
pub extern "C" fn tli_survival_abi_version_v1() -> u32 {
    if cfg!(incompatible) { 2 } else { 1 }
}
#[no_mangle]
pub extern "C" fn tli_survival_input_size_v1() -> u32 { 264 }
#[no_mangle]
pub extern "C" fn tli_survival_output_size_v1() -> u32 { 176 }
#[no_mangle]
pub extern "C" fn tli_survival_batch_v1(
    _inputs: *const f64, _input_count: usize, _outputs: *mut f64, _output_count: usize,
) -> i32 { 4 }
