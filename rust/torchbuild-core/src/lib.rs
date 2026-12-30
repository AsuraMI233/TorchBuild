//! C ABI for the talent budget. Buffer checks and panic handling adapted
//! from the supplied TLI_CSharp_Rust_Interop_Starter.
pub mod hit;
pub mod survival;
use std::{
    mem::{align_of, size_of},
    panic::{catch_unwind, AssertUnwindSafe},
};

const MAX_BATCH: usize = 1_000_000;
const OK: i32 = 0;
const INVALID_POINTER: i32 = 1;
const INVALID_LENGTH: i32 = 2;
const INVALID_INPUT: i32 = 3;
const INTERNAL: i32 = 4;

#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
pub struct BudgetInput {
    pub budget: i32,
    pub panels: [i32; 4],
}

#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct BudgetOutput {
    pub spent: i32,
    pub remaining: i32,
    pub can_add: i32,
}

fn calculate(input: BudgetInput) -> Option<BudgetOutput> {
    if input.budget < 0 || input.panels.iter().any(|&points| points < 0) {
        return None;
    }
    let spent = input.panels.into_iter().try_fold(0i32, i32::checked_add)?;
    let remaining = input.budget - spent;
    Some(BudgetOutput {
        spent,
        remaining,
        can_add: i32::from(remaining > 0),
    })
}

#[no_mangle]
pub extern "C" fn tli_talent_budget_abi_version_v1() -> u32 {
    1
}
#[no_mangle]
pub extern "C" fn tli_talent_budget_input_size_v1() -> u32 {
    size_of::<BudgetInput>() as u32
}
#[no_mangle]
pub extern "C" fn tli_talent_budget_output_size_v1() -> u32 {
    size_of::<BudgetOutput>() as u32
}

fn end<T>(start: usize, count: usize) -> Option<usize> {
    start.checked_add(count.checked_mul(size_of::<T>())?)
}

/// # Safety
/// Caller provides live, aligned, initialized inputs and writable outputs of
/// the stated lengths. No concurrent access to outputs or writes to inputs.
/// Range checks do not establish that arbitrary native addresses are valid.
#[no_mangle]
pub unsafe extern "C" fn tli_talent_budget_batch_v1(
    inputs: *const BudgetInput,
    input_count: usize,
    outputs: *mut BudgetOutput,
    output_count: usize,
) -> i32 {
    if input_count != output_count || input_count > MAX_BATCH {
        return INVALID_LENGTH;
    }
    if input_count == 0 {
        return OK;
    }
    let start_in = inputs as usize;
    let start_out = outputs as usize;
    if inputs.is_null()
        || outputs.is_null()
        || start_in % align_of::<BudgetInput>() != 0
        || start_out % align_of::<BudgetOutput>() != 0
    {
        return INVALID_POINTER;
    }
    let Some(end_in) = end::<BudgetInput>(start_in, input_count) else {
        return INVALID_POINTER;
    };
    let Some(end_out) = end::<BudgetOutput>(start_out, output_count) else {
        return INVALID_POINTER;
    };
    if start_in < end_out && start_out < end_in {
        return INVALID_POINTER;
    }
    catch_unwind(AssertUnwindSafe(|| {
        for index in 0..input_count {
            if calculate(unsafe { inputs.add(index).read() }).is_none() {
                return INVALID_INPUT;
            }
        }
        // Inputs cannot change. The first pass rejected every invalid row.
        for index in 0..input_count {
            let value = calculate(unsafe { inputs.add(index).read() }).unwrap();
            unsafe { outputs.add(index).write(value) };
        }
        OK
    }))
    .unwrap_or(INTERNAL)
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ptr::{null, null_mut};

    #[test]
    fn golden_batch() {
        let cases = include_str!("../../../tools/talent_budget/golden.csv");
        let (inputs, expected): (Vec<_>, Vec<_>) = cases.lines().skip(1).map(|row| {
            let v: Vec<i32> = row.split(',').skip(1).map(|n| n.parse().unwrap()).collect();
            (
                BudgetInput { budget: v[0], panels: v[1..5].try_into().unwrap() },
                BudgetOutput { spent: v[5], remaining: v[6], can_add: v[7] },
            )
        }).unzip();
        let mut results = vec![BudgetOutput::default(); inputs.len()];
        assert_eq!(unsafe {
            tli_talent_budget_batch_v1(inputs.as_ptr(), inputs.len(), results.as_mut_ptr(), results.len())
        }, OK);
        assert_eq!(results, expected);
    }

    #[test]
    fn validates_layout_and_counts() {
        assert_eq!(tli_talent_budget_abi_version_v1(), 1);
        assert_eq!(tli_talent_budget_input_size_v1(), 20);
        assert_eq!(tli_talent_budget_output_size_v1(), 12);
        unsafe {
            assert_eq!(tli_talent_budget_batch_v1(null(), 0, null_mut(), 0), OK);
            assert_eq!(tli_talent_budget_batch_v1(null(), 1, null_mut(), 0), INVALID_LENGTH);
            assert_eq!(tli_talent_budget_batch_v1(null(), MAX_BATCH + 1, null_mut(), MAX_BATCH + 1), INVALID_LENGTH);
            assert_eq!(tli_talent_budget_batch_v1(null(), 1, null_mut(), 1), INVALID_POINTER);
        }
    }

    #[test]
    fn rejects_bad_ranges() {
        let mut input = [BudgetInput::default(); 2];
        let ptr = input.as_mut_ptr();
        let mut output = BudgetOutput::default();
        unsafe {
            assert_eq!(tli_talent_budget_batch_v1(ptr, 1, ptr.cast(), 1), INVALID_POINTER);
            let misaligned = (ptr as *const u8).add(1).cast();
            assert_eq!(tli_talent_budget_batch_v1(misaligned, 1, &mut output, 1), INVALID_POINTER);
            let wrapped = (usize::MAX & !3) as *const BudgetInput;
            assert_eq!(tli_talent_budget_batch_v1(wrapped, 1, &mut output, 1), INVALID_POINTER);
        }
    }

    #[test]
    fn bad_row_leaves_whole_output_alone() {
        for bad in [
            BudgetInput { budget: -1, panels: [0; 4] },
            BudgetInput { budget: 115, panels: [0, -1, 0, 0] },
            BudgetInput { budget: i32::MAX, panels: [i32::MAX, 1, 0, 0] },
        ] {
            let inputs = [BudgetInput::default(), bad];
            let marker = BudgetOutput { spent: -42, remaining: -42, can_add: -42 };
            let mut output = [marker; 2];
            assert_eq!(unsafe {
                tli_talent_budget_batch_v1(inputs.as_ptr(), 2, output.as_mut_ptr(), 2)
            }, INVALID_INPUT);
            assert_eq!(output, [marker; 2]);
        }
    }
}
