# Finance module — v0.8

## Monetary units
All amounts stored in the database are integer tiyn. Convert user-entered tenge to tiyn at the UI boundary; do not store decimal currency values.

## Effective terms
Each case or separate assignment has its own dated financial terms. A receipt uses the terms effective on the payment date. A later change affects only later receipts. Each distribution stores a snapshot of contract party, tax rate, user share rate and effective terms date.

## Receipt processing
A payment is an actual receipt. It may be allocated across multiple matters, but total allocations cannot exceed the payment amount. Each allocation produces its own immutable distribution. Unallocated remainder stays unallocated and does not create partner shares until allocated.

## Internal allocation rules
- User contract: deduction is calculated before split; the deduction is recorded as the user's tax amount.
- Partner contract: deduction is calculated before split; user's tax amount is zero.
- No contract: deduction and user's tax amount are zero.
- User share is rounded half-up to the nearest tiyn; partner receives the remainder so the distribution base reconciles exactly.

## Actual transfers
A transfer is recorded only when money is actually passed between parties. It is separate from the calculated entitlement. The balance calculation keeps User-to-Partner and Partner-to-User obligations separate; it does not net them automatically. Transfer allocations are tied to the distribution records they settle.

## Corrections
Payments, allocations, distributions, transfers and transfer allocations are immutable in the current database schema. Reversal/correction workflows must be implemented as separate compensating records before the module is exposed in the UI. Do not edit posted financial rows directly.
