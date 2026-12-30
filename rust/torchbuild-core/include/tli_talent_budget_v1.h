#ifndef TLI_TALENT_BUDGET_V1_H
#define TLI_TALENT_BUDGET_V1_H

#include <stdint.h>
#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

typedef struct {
    int32_t budget;
    int32_t panels[4];
} tli_talent_budget_input_v1;

typedef struct {
    int32_t spent;
    int32_t remaining;
    int32_t can_add;
} tli_talent_budget_output_v1;

uint32_t tli_talent_budget_abi_version_v1(void);
uint32_t tli_talent_budget_input_size_v1(void);
uint32_t tli_talent_budget_output_size_v1(void);

/* Buffers remain caller-owned. They must be valid, aligned, disjoint, and
   stable throughout the call. Pointers may be null when both counts are zero.
   Equal counts of at most 1,000,000. Discard all outputs on nonzero status.
   Codes: 0 success, 1 pointer/range, 2 count, 3 bad input, 4 internal. */
int32_t tli_talent_budget_batch_v1(
    const tli_talent_budget_input_v1 *inputs, size_t input_count,
    tli_talent_budget_output_v1 *outputs, size_t output_count);

#ifdef __cplusplus
}
#endif
#endif
