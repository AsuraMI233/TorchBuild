#ifndef TLI_SURVIVAL_V1_H
#define TLI_SURVIVAL_V1_H
#include <stddef.h>
#include <stdint.h>

/* Type order: physical, lightning, cold, fire, erosion. Fractions use 0.5 for 50%. */
typedef struct {
    double max_life, life, max_shield, shield, barrier, barrier_fraction;
    double life_regen, shield_regen, delay, charge;
    double evade, avoid, block_chance, block_ratio;
    double dot, duration, interval, blocked;
    double damage[5], mitigation[5], bypass[5];
} tli_survival_input_v1;

/* -1 denotes an unavailable metric. Death=-1 means alive through duration. */
typedef struct {
    double threshold, safe_hit, ehp, average_ehp, blocked_threshold, lethal_probability;
    double hit_after, absorbed, hit_life, hit_shield, hit_barrier, hit_lethal;
    double death, events, end_life, end_shield, end_barrier;
    double by_type[5];
} tli_survival_output_v1;

uint32_t tli_survival_abi_version_v1(void);
uint32_t tli_survival_input_size_v1(void);
uint32_t tli_survival_output_size_v1(void);
int32_t tli_survival_batch_v1(const tli_survival_input_v1 *inputs, size_t input_count,
                             tli_survival_output_v1 *outputs, size_t output_count);
#endif
