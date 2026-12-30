#ifndef TLI_DAMAGE_V1_H
#define TLI_DAMAGE_V1_H
#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct {
    double base_min, base_max, skill_multiplier, increased, more_product;
    double mitigation_multiplier, crit_chance, crit_multiplier, double_chance;
    double actions_per_second, hits_per_action, hit_chance, uptime, overlap;
} tli_damage_hit_input_v1;

typedef struct {
    double noncrit_average, expected_hit, effective_rate, modeled_dps;
} tli_damage_hit_output_v1;

uint32_t tli_damage_abi_version_v1(void);
uint32_t tli_damage_input_size_v1(void);
uint32_t tli_damage_output_size_v1(void);

/* Equal counts, at most 1,000,000. Disjoint aligned buffers owned by caller.
 * Buffers stay valid and stable for the synchronous call. Discard all outputs
 * on nonzero status. Codes: 0 success, 1 pointer/range, 2 count, 3 bad input,
 * 4 internal. Both counts zero accept NULL.
 */
int32_t tli_damage_hit_batch_v1(const tli_damage_hit_input_v1 *inputs, size_t input_count,
                              tli_damage_hit_output_v1 *outputs, size_t output_count);

#ifdef __cplusplus
}
#endif
#endif
