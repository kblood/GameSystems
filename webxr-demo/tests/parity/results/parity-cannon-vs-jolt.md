# Physics parity: cannon vs jolt

637 metrics: **605 pass**, 27 better, 5 info, 0 known, **0 regression**

| metric | cannon | jolt | delta | tolerance | ref | verdict |
|---|---:|---:|---:|---|---:|---|
| adapter.bounce.ratio | 0.05075 | 1.93e-5 | -0.05073 | 5% or 0.02 | 0 | better (closer to the analytic reference 0 (error 0.0000193 vs 0.0507)) |
| adapter.contact.impulseRatio | 1.192 | 1.004 | -0.188 | 10% or 0.05 | 1 | better (closer to the analytic reference 1 (error 0.00386 vs 0.192)) |
| adapter.friction.mu | 0 | 0.3 | 0.3 | 10% or 0.02 | 0.3 | better (closer to the analytic reference 0.3 (error 0.00000381 vs 0.300)) |
| aster.corner40.usGradDegPerG | 0.5617 | 0.428 | -0.1338 | 20% or 0.1 | 0 | better (closer to the analytic reference 0 (error 0.428 vs 0.562)) |
| aster.wall120.reboundMps | 7.039 | 0.5009 | -6.538 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.501 vs 7.04)) |
| aster.wall30.finalSpeed | 1.066 | 0.1022 | -0.9639 | 5% or 0.5 |  | better (lower is better) |
| aster.wall30.reboundMps | 1.127 | 0.1143 | -1.013 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.114 vs 1.13)) |
| aster.wall50.finalSpeed | 1.516 | 0.2057 | -1.311 | 5% or 0.5 |  | better (lower is better) |
| aster.wall50.reboundMps | 1.649 | 0.2451 | -1.404 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.245 vs 1.65)) |
| aster.wall60.finalSpeed | 3.18 | 0.1341 | -3.046 | 5% or 0.5 |  | better (lower is better) |
| aster.wall60.reboundMps | 3.312 | 0.1656 | -3.146 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.166 vs 3.31)) |
| crash.tbone.dvA | 28.52 | 6.815 | -21.71 | 15% or 0.35 | 8.342 | better (closer to the analytic reference 8.341575997362348 (error 1.53 vs 20.2)) |
| crash.tbone.dvB | 31.43 | 5.667 | -25.77 | 15% or 0.35 | 6.936 | better (closer to the analytic reference 6.936201780415431 (error 1.27 vs 24.5)) |
| crash.tbone.dvRatioAB | 0.9074 | 1.203 | 0.2952 | 5% or 0.000001 | 1.203 | better (closer to the analytic reference 1.2026143790849673 (error 0.00 vs 0.295)) |
| crash.tbone.healthLossA | 1 | 0.01902 | -0.981 | 15% or 0.35 | 0.04524 | better (closer to the analytic reference 0.045238277138094876 (error 0.0262 vs 0.955)) |
| crash.tbone.healthLossB | 1 | 0.006671 | -0.9933 | 15% or 0.35 | 0.02069 | better (closer to the analytic reference 0.020691074148755383 (error 0.0140 vs 0.979)) |
| crash.tbone.measuredDvA | 6.858 | 8.162 | 1.304 | 12% or 0.4 | 8.342 | better (closer to the analytic reference 8.341575997362348 (error 0.179 vs 1.48)) |
| crash.tbone.measuredDvB | 3.79 | 4.816 | 1.027 | 12% or 0.4 | 6.936 | better (closer to the analytic reference 6.936201780415431 (error 2.12 vs 3.15)) |
| halden.wall120.reboundMps | 2.191 | 0.5818 | -1.609 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.582 vs 2.19)) |
| halden.wall30.finalSpeed | 1.044 | 0.1207 | -0.9237 | 5% or 0.5 |  | better (lower is better) |
| halden.wall30.reboundMps | 1.114 | 0.1365 | -0.9774 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.136 vs 1.11)) |
| halden.wall50.reboundMps | 0.7045 | 0.1717 | -0.5328 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.172 vs 0.705)) |
| halden.wall60.finalSpeed | 1.611 | 0.2494 | -1.362 | 5% or 0.5 |  | better (lower is better) |
| halden.wall60.reboundMps | 1.77 | 0.2935 | -1.476 | 5% or 0.5 | 0 | better (closer to the analytic reference 0 (error 0.294 vs 1.77)) |
| vireo.ramp20_25.followedGrade | 0 | 1 | 1 | exact |  | better (higher is better) |
| vireo.ramp20_25.minSpeedRatio | -0.1653 | 0.787 | 0.9522 | 8% or 0.03 |  | better (higher is better) |
| vireo.ramp20_25.passed | 0 | 1 | 1 | exact | 1 | better (higher is better) |
| aster.adapter.inertia.yy | 3151 | 2812 | -339.4 | info |  | info (differs; no verdict for this metric) |
| aster.adapter.inertia.zz | 564.3 | 834.7 | 270.5 | info |  | info (differs; no verdict for this metric) |
| halden.adapter.inertia.yy | 3964 | 3538 | -426.4 | info |  | info (differs; no verdict for this metric) |
| halden.adapter.inertia.zz | 689.3 | 1141 | 452 | info |  | info (differs; no verdict for this metric) |
| halden.sine80.headingDeg | 0.8237 | -0.3254 | -1.149 | info |  | info (differs; no verdict for this metric) |
