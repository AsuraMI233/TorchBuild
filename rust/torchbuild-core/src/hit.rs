//! Conservative numeric ABI for a single normalized damage packet.
//! No ownership crosses the boundary; no game-specific parsing or network calls.
use std::{mem::{align_of, size_of}, panic::{catch_unwind, AssertUnwindSafe}};

pub const ABI_VERSION: u32 = 1;
pub const MAX_BATCH: usize = 1_000_000;
pub const OK: i32 = 0;
pub const INVALID_POINTER: i32 = 1;
pub const INVALID_LENGTH: i32 = 2;
pub const INVALID_INPUT: i32 = 3;
pub const PANIC: i32 = 4;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct HitInput {
    pub base_min: f64,
    pub base_max: f64,
    pub skill_multiplier: f64,
    pub increased: f64,
    pub more_product: f64,
    pub mitigation_multiplier: f64,
    pub crit_chance: f64,
    pub crit_multiplier: f64,
    pub double_chance: f64,
    pub actions_per_second: f64,
    pub hits_per_action: f64,
    pub hit_chance: f64,
    pub uptime: f64,
    pub overlap: f64,
}
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
pub struct HitOutput {
    pub noncrit_average: f64,
    pub expected_hit: f64,
    pub effective_rate: f64,
    pub modeled_dps: f64,
}

fn bounded(value: f64, lo: f64, hi: f64) -> bool {
    value.is_finite() && value >= lo && value <= hi
}

// This matches only the normalized hit packet of the Python prototype,
// with pre-resolved more groups, defense, type conversion and conditions.
pub fn calculate(x: HitInput) -> Option<HitOutput> {
    if !bounded(x.base_min, 0.0, 1e15)
        || !bounded(x.base_max, x.base_min, 1e15)
        || !bounded(x.skill_multiplier, 0.0, 1000.0)
        || !bounded(x.increased, -1.0, 1e6)
        || !bounded(x.more_product, 0.0, 1e12)
        || !bounded(x.mitigation_multiplier, 0.0, 10.0)
        || !bounded(x.crit_chance, 0.0, 1.0)
        || !bounded(x.crit_multiplier, 1.0, 100.0)
        || !bounded(x.double_chance, 0.0, 1.0)
        || !bounded(x.actions_per_second, 0.0, 1000.0)
        || !bounded(x.hits_per_action, 0.0, 1000.0)
        || !bounded(x.hit_chance, 0.0, 1.0)
        || !bounded(x.uptime, 0.0, 1.0)
        || !bounded(x.overlap, 0.0, 1.0) {
        return None;
    }
    let factor = x.skill_multiplier * (1.0 + x.increased)
        * x.more_product * x.mitigation_multiplier;
    let average = (x.base_min * factor + x.base_max * factor) / 2.0;
    let expected = average * (1.0 + x.crit_chance * (x.crit_multiplier - 1.0))
        * (1.0 + x.double_chance);
    let rate = x.actions_per_second * x.hits_per_action * x.hit_chance
        * x.uptime * x.overlap;
    let dps = expected * rate;
    if !dps.is_finite() { return None; }
    Some(HitOutput { noncrit_average: average, expected_hit: expected, effective_rate: rate, modeled_dps: dps })
}

#[no_mangle]
pub extern "C" fn tli_damage_abi_version_v1() -> u32 { ABI_VERSION }
#[no_mangle]
pub extern "C" fn tli_damage_input_size_v1() -> u32 { size_of::<HitInput>() as u32 }
#[no_mangle]
pub extern "C" fn tli_damage_output_size_v1() -> u32 { size_of::<HitOutput>() as u32 }

/// # Safety
/// Caller must supply initialized, aligned readable inputs and writable output
/// storage of the lengths given, valid for the duration of this synchronous call.
/// Buffers must not overlap, and must not be concurrently accessed/mutated.
/// This interface cannot ascertain the validity of arbitrary native addresses.
/// Output may be partially written on error; discard it unless return is OK.
#[no_mangle]
pub unsafe extern "C" fn tli_damage_hit_batch_v1(
    inputs: *const HitInput, input_count: usize,
    outputs: *mut HitOutput, output_count: usize,
) -> i32 {
    if input_count != output_count || input_count > MAX_BATCH { return INVALID_LENGTH; }
    if input_count == 0 { return OK; }
    if inputs.is_null() || outputs.is_null()
        || (inputs as usize) % align_of::<HitInput>() != 0
        || (outputs as usize) % align_of::<HitOutput>() != 0 { return INVALID_POINTER; }
    let Some(in_end) = (inputs as usize).checked_add(input_count * size_of::<HitInput>()) else { return INVALID_POINTER; };
    let Some(out_end) = (outputs as usize).checked_add(output_count * size_of::<HitOutput>()) else { return INVALID_POINTER; };
    if (inputs as usize) < out_end && (outputs as usize) < in_end { return INVALID_POINTER; }
    let run = catch_unwind(AssertUnwindSafe(|| {
        for i in 0..input_count {
            // SAFETY: caller provides valid buffers; length, alignment and
            // non-overlap were checked above. No references escape this call.
            let value = unsafe { inputs.add(i).read() };
            let Some(result) = calculate(value) else { return INVALID_INPUT; };
            unsafe { outputs.add(i).write(result) };
        }
        OK
    }));
    run.unwrap_or(PANIC)
}

#[cfg(test)]
mod tests {
    use super::*;
    fn sample() -> HitInput {
        HitInput { base_min: 100., base_max: 100., skill_multiplier: 2.,
            increased: 0.5, more_product: 1.2, mitigation_multiplier: 0.8,
            crit_chance: 0.25, crit_multiplier: 2., double_chance: 0.1,
            actions_per_second: 2., hits_per_action: 1., hit_chance: 1.,
            uptime: 1., overlap: 1. }
    }
    fn near(a:f64,b:f64) { assert!((a-b).abs() <= 1e-10 * b.abs().max(1.0), "{a} vs {b}"); }
    #[test] fn sample_formula() {
        let r=calculate(sample()).unwrap();
        near(r.noncrit_average,288.); near(r.expected_hit,396.);
        near(r.effective_rate,2.); near(r.modeled_dps,792.);
    }
    #[test] fn zero_uptime() { let mut x=sample(); x.uptime=0.; near(calculate(x).unwrap().modeled_dps,0.); }
    #[test] fn bad_probability() { let mut x=sample(); x.crit_chance=1.1; assert!(calculate(x).is_none()); }
    #[test] fn nan() { let mut x=sample(); x.base_max=f64::NAN; assert!(calculate(x).is_none()); }
    #[test] fn negative_range() { let mut x=sample(); x.base_max=99.; assert!(calculate(x).is_none()); }
    #[test] fn layout() {
        assert_eq!(tli_damage_abi_version_v1(),1); assert_eq!(size_of::<HitInput>(),112);
        assert_eq!(size_of::<HitOutput>(),32);
    }
    #[test] fn batch() {
        let inputs=[sample(),sample()]; let mut out=[HitOutput::default();2];
        assert_eq!(unsafe {tli_damage_hit_batch_v1(inputs.as_ptr(),2,out.as_mut_ptr(),2)},OK);
        near(out[0].modeled_dps,792.); assert_eq!(out[0],out[1]);
    }
    #[test] fn batch_bounds() {
        assert_eq!(unsafe {tli_damage_hit_batch_v1(std::ptr::null(),1,std::ptr::null_mut(),0)},INVALID_LENGTH);
        assert_eq!(unsafe {tli_damage_hit_batch_v1(std::ptr::null(),MAX_BATCH+1,std::ptr::null_mut(),MAX_BATCH+1)},INVALID_LENGTH);
        assert_eq!(unsafe {tli_damage_hit_batch_v1(std::ptr::null(),0,std::ptr::null_mut(),0)},OK);
        assert_eq!(unsafe {tli_damage_hit_batch_v1(std::ptr::null(),1,std::ptr::null_mut(),1)},INVALID_POINTER);
    }
    #[test] fn batch_invalid() {
        let x=HitInput{crit_chance:-1.,..sample()}; let mut out=HitOutput::default();
        assert_eq!(unsafe {tli_damage_hit_batch_v1(&x,1,&mut out,1)},INVALID_INPUT);
    }
    #[test] fn overlap_rejected() {
        let mut x=sample();
        let p=&mut x as *mut HitInput;
        assert_eq!(unsafe {tli_damage_hit_batch_v1(p,1,p.cast::<HitOutput>(),1)},INVALID_POINTER);
    }
}
