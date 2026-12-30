use crate::{end, INTERNAL, INVALID_INPUT, INVALID_LENGTH, INVALID_POINTER, OK};
use std::{
    mem::{align_of, size_of},
    panic::{catch_unwind, AssertUnwindSafe},
};

const TYPES: usize = 5;

#[repr(C)]
#[derive(Clone, Copy)]
pub struct Input {
    max_life: f64,
    life: f64,
    max_shield: f64,
    shield: f64,
    barrier: f64,
    barrier_fraction: f64,
    life_regen: f64,
    shield_regen: f64,
    delay: f64,
    charge: f64,
    evade: f64,
    avoid: f64,
    block_chance: f64,
    block_ratio: f64,
    dot: f64,
    duration: f64,
    interval: f64,
    blocked: f64,
    damage: [f64; TYPES],
    mitigation: [f64; TYPES],
    bypass: [f64; TYPES],
}

#[repr(C)]
#[derive(Debug)]
pub struct Output {
    threshold: f64,
    safe_hit: f64,
    ehp: f64,
    average_ehp: f64,
    blocked_threshold: f64,
    lethal_probability: f64,
    hit_after: f64,
    absorbed: f64,
    hit_life: f64,
    hit_shield: f64,
    hit_barrier: f64,
    hit_lethal: f64,
    death: f64,
    events: f64,
    end_life: f64,
    end_shield: f64,
    end_barrier: f64,
    by_type: [f64; TYPES],
}

impl Input {
    fn valid(&self) -> bool {
        const MAX: f64 = 1e15;
        let between = |x, min, max| x >= min && x <= max;
        let dot = self.dot == 1.;
        let odds = [self.evade, self.avoid, self.block_chance, self.block_ratio];
        between(self.max_life, 0., MAX)
            && between(self.life, 0., self.max_life)
            && between(self.max_shield, 0., MAX)
            && between(self.shield, 0., self.max_shield)
            && between(self.barrier, 0., MAX)
            && between(self.delay, 0., 600.)
            && [self.life_regen, self.shield_regen, self.charge]
                .into_iter()
                .all(|v| between(v, 0., MAX))
            && between(self.barrier_fraction, 0., 1.)
            && odds.into_iter().all(|v| between(v, 0., 1.))
            && [0., 1.].contains(&self.dot)
            && [0., 1.].contains(&self.blocked)
            && between(self.duration, 0.01, 600.)
            && between(self.interval, 0.01, if dot { 1. } else { 600. })
            && (!dot || self.blocked == 0. && odds.into_iter().all(|v| v == 0.))
            && self.damage.into_iter().all(|v| between(v, 0., MAX))
            && self.damage.iter().any(|&v| v > 0.)
            && self.mitigation.into_iter().all(|v| between(v, 0., 1100.))
            && self.bypass.into_iter().all(|v| between(v, 0., 1.))
    }
}

#[derive(Clone, Copy)]
struct Pools {
    life: f64,
    shield: f64,
    barrier: f64,
}

#[derive(Clone, Copy)]
struct Mix {
    factor: f64,
    bypass: f64,
}

struct Impact {
    pools: Pools,
    after: f64,
    absorbed: f64,
    lethal: bool,
}

fn threshold(pools: Pools, mix: Mix, barrier_fraction: f64) -> f64 {
    if pools.life <= 0. {
        return 0.;
    }
    if mix.factor == 0. {
        return f64::INFINITY;
    }
    let bypass_limit = if mix.bypass > 0. {
        pools.life / mix.bypass
    } else {
        f64::INFINITY
    };
    let limit = bypass_limit.min(pools.life + pools.shield);
    let proportional = if barrier_fraction < 1. {
        limit / (1. - barrier_fraction)
    } else {
        f64::INFINITY
    };
    let value = proportional.min(limit + pools.barrier) / mix.factor;
    let integer = value.round_ties_even();
    if mix.factor != 1. && (1. ..9_007_199_254_740_992.).contains(&integer)
        && value.to_bits().abs_diff(integer.to_bits()) <= 1
    {
        return integer;
    }
    value
}

fn take(pools: Pools, mix: Mix, fraction: f64, raw: f64) -> Impact {
    let after = raw * mix.factor;
    let absorbed = pools.barrier.min(after * fraction);
    let remaining = after - absorbed;
    let bypass = remaining * mix.bypass;
    let from_shield = pools.shield.min((remaining - bypass).max(0.));
    let lethal = raw >= threshold(pools, mix, fraction);
    Impact {
        after,
        absorbed,
        lethal,
        pools: Pools {
            life: if lethal {
                0.
            } else {
                (pools.life - (remaining - from_shield)).max(f64::from_bits(1))
            },
            shield: pools.shield - from_shield,
            barrier: pools.barrier - absorbed,
        },
    }
}

fn recover(pools: Pools, row: &Input, dt: f64, quiet: f64, recharge: bool) -> Pools {
    let charging = if recharge {
        (quiet + dt - row.delay).max(0.) - (quiet - row.delay).max(0.)
    } else {
        0.
    };
    Pools {
        life: (pools.life + row.life_regen * dt).min(row.max_life),
        shield: (pools.shield + row.shield_regen * dt + row.charge * charging).min(row.max_shield),
        ..pools
    }
}

fn optional(value: f64) -> f64 {
    if value.is_finite() { value } else { -1. }
}

fn calculate(row: &Input) -> Output {
    let (mut raw, mut mitigated, mut bypass) = (0., 0., 0.);
    let (mut single, mut count) = (0, 0);
    for i in 0..TYPES {
        if row.damage[i] > 0. {
            single = i;
            count += 1;
        }
        raw += row.damage[i];
        let part = row.damage[i] * row.mitigation[i];
        mitigated += part;
        bypass += part * row.bypass[i];
    }
    let mix = if count == 1 {
        Mix { factor: row.mitigation[single], bypass: row.bypass[single] }
    } else {
        Mix {
            factor: mitigated / raw,
            bypass: if mitigated > 0. { (bypass / mitigated).min(1.) } else { 0. },
        }
    };
    let blocked = Mix { factor: mix.factor * (1. - row.block_ratio), ..mix };
    let dot = row.dot == 1.;
    let initial = Pools { life: row.life, shield: row.shield, barrier: row.barrier };
    let fraction = if dot { 0. } else { row.barrier_fraction };
    let lethal_at = threshold(initial, mix, fraction);
    let ehp = threshold(Pools { barrier: 0., ..initial }, mix, 0.);
    let landed = (1. - row.evade) * (1. - row.avoid);
    let average_factor = landed * (1. - row.block_chance * row.block_ratio);
    let hit = take(initial, mix, fraction, raw);
    let blocked_at = threshold(initial, blocked, fraction);
    let lethal_probability = if dot {
        -1.
    } else {
        let unblocked_lethal = if hit.lethal { 1. - row.block_chance } else { 0. };
        let blocked_lethal = if raw >= blocked_at { row.block_chance } else { 0. };
        landed * (unblocked_lethal + blocked_lethal)
    };

    let mut stress = initial;
    let mut death = if stress.life <= 0. { 0. } else { -1. };
    let (mut quiet, mut events) = (0., 0.);
    let branch = if row.blocked == 1. { blocked } else { mix };
    for i in 0..(row.duration / row.interval).ceil() as usize {
        let start = i as f64 * row.interval;
        if death >= 0. || start >= row.duration {
            break;
        }
        let dt = row.interval.min(row.duration - start);
        let step = take(stress, branch, fraction, raw * if dot { dt } else { 1. });
        stress = step.pools;
        events += 1.;
        if step.lethal {
            death = if dot { start + dt } else { start };
            break;
        }
        if step.after > 0. {
            quiet = 0.;
        }
        stress = recover(stress, row, dt, quiet, !dot || step.after == 0.);
        quiet += dt;
    }

    Output {
        threshold: optional(lethal_at),
        safe_hit: if !dot && lethal_at > 0. && lethal_at <= 9_007_199_254_740_992. {
            lethal_at.ceil() - 1.
        } else { -1. },
        ehp: optional(ehp),
        average_ehp: if average_factor > 0. { optional(ehp / average_factor) } else { -1. },
        blocked_threshold: if dot { -1. } else { optional(blocked_at) },
        lethal_probability,
        hit_after: hit.after,
        absorbed: hit.absorbed,
        hit_life: hit.pools.life,
        hit_shield: hit.pools.shield,
        hit_barrier: hit.pools.barrier,
        hit_lethal: u8::from(hit.lethal) as f64,
        death,
        events,
        end_life: stress.life,
        end_shield: stress.shield,
        end_barrier: stress.barrier,
        by_type: std::array::from_fn(|i| optional(threshold(initial, Mix {
            factor: row.mitigation[i], bypass: row.bypass[i]
        }, fraction))),
    }
}

#[no_mangle]
pub extern "C" fn tli_survival_abi_version_v1() -> u32 { 1 }
#[no_mangle]
pub extern "C" fn tli_survival_input_size_v1() -> u32 { size_of::<Input>() as u32 }
#[no_mangle]
pub extern "C" fn tli_survival_output_size_v1() -> u32 { size_of::<Output>() as u32 }

/// # Safety
/// The caller supplies live, aligned and disjoint buffers of the given lengths.
#[no_mangle]
pub unsafe extern "C" fn tli_survival_batch_v1(
    inputs: *const Input,
    input_count: usize,
    outputs: *mut Output,
    output_count: usize,
) -> i32 {
    if input_count != output_count || input_count > 64 { return INVALID_LENGTH; }
    if input_count == 0 { return OK; }
    let start_in = inputs as usize;
    let start_out = outputs as usize;
    if inputs.is_null() || outputs.is_null()
        || start_in % align_of::<Input>() != 0 || start_out % align_of::<Output>() != 0 {
        return INVALID_POINTER;
    }
    let Some(end_in) = end::<Input>(start_in, input_count) else { return INVALID_POINTER; };
    let Some(end_out) = end::<Output>(start_out, output_count) else { return INVALID_POINTER; };
    if start_in < end_out && start_out < end_in { return INVALID_POINTER; }
    catch_unwind(AssertUnwindSafe(|| {
        let input = unsafe { std::slice::from_raw_parts(inputs, input_count) };
        if input.iter().any(|row| !row.valid()) { return INVALID_INPUT; }
        for (i, row) in input.iter().enumerate() {
            unsafe { outputs.add(i).write(calculate(row)); }
        }
        OK
    })).unwrap_or(INTERNAL)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn armored() -> Input {
        Input {
            max_life: 1000., life: 1000., max_shield: 500., shield: 500., barrier: 300.,
            barrier_fraction: 0.5, life_regen: 0., shield_regen: 0., delay: 2., charge: 100.,
            evade: 0., avoid: 0., block_chance: 0., block_ratio: 0., dot: 0., duration: 7.,
            interval: 3., blocked: 0., damage: [3800., 0., 0., 0., 0.],
            mitigation: [9. / 19., 1., 1., 1., 1.], bypass: [0.; TYPES],
        }
    }

    #[test]
    fn equality_and_representable_neighbor() {
        let mut row = armored();
        let at = calculate(&row);
        assert_eq!((at.threshold, at.safe_hit, at.hit_lethal), (3800., 3799., 1.));
        row.damage[0] = f64::from_bits(3800_f64.to_bits() - 1);
        assert_eq!(calculate(&row).hit_lethal, 0.);
        row.damage[0] = f64::from_bits(3800_f64.to_bits() + 1);
        assert_eq!(calculate(&row).hit_lethal, 1.);
        row.life += 0.000_000_01;
        assert_eq!(calculate(&row).safe_hit, 3800.);
    }

    #[test]
    fn bypass_and_damage_over_time() {
        let mut row = armored();
        row.dot = 1.;
        row.interval = 0.5;
        row.damage[0] = 1000.;
        row.mitigation[0] = 1.;
        row.bypass[0] = 1.;
        let report = calculate(&row);
        assert_eq!((report.death, report.end_shield, report.absorbed, report.end_barrier), (1., 500., 0., 300.));
        assert_eq!(report.safe_hit, -1.);
    }

    #[test]
    fn resistance_boundary_and_fraction() {
        let mut row = armored();
        row.max_life = 114.;
        row.life = 114.;
        row.shield = 0.;
        row.barrier = 0.;
        row.damage = [0., 0., 0., 200., 0.];
        row.mitigation[3] = 0.57;
        let exact = calculate(&row);
        assert_eq!((exact.threshold, exact.safe_hit, exact.hit_lethal), (200., 199., 1.));
        row.damage[3] = f64::from_bits(200_f64.to_bits() - 1);
        assert_eq!(calculate(&row).hit_lethal, 0.);
        row.damage[3] = 200.;
        row.life -= 0.00000001;
        assert!(calculate(&row).threshold < 200.);
        row.life += 0.00000002;
        row.max_life = row.life;
        let fraction = calculate(&row);
        assert!(fraction.threshold > 200.);
        assert_eq!((fraction.safe_hit, fraction.hit_lethal), (200., 0.));
    }

    #[test]
    fn abi_validates_entire_batch_before_writing() {
        let mut entries = [armored(); 2];
        entries[1].life = f64::NAN;
        let mut out = [calculate(&armored()), calculate(&armored())];
        assert_eq!(unsafe { tli_survival_batch_v1(entries.as_ptr(), 2, out.as_mut_ptr(), 2) }, INVALID_INPUT);
        assert_eq!(out[0].threshold, 3800.);
        assert_eq!(unsafe { tli_survival_batch_v1(entries.as_ptr(), 2, entries.as_mut_ptr().cast(), 2) }, INVALID_POINTER);
    }
}
