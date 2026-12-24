# Ynode.Claude – NNUE design

The engine's own network: own data (own self-play), own trainer, own inference.
No third-party network or third-party engine data is used for training.

Status: design. Decisions below come from the user's NNUE discussion; open values are marked.

## Code layout

Everything for training lives in the engine project, in `Ynode.Claude/Training/`
(user's decision: one project, one folder):

- `Training/Datagen.cs`: the `datagen` engine command.
- `Training/Scripts/`: helper scripts (e.g. `datagen_night.ps1`); they are not compiled.
- Later: data filter, trainer and network export, run as engine commands.

Data files stay outside git in `Y:\ORHAN\Ynode.Claude.Data\` and are never committed.

## Pipeline

1. **Datagen** (engine command): self-play of Ynode.Claude itself. Generation 0 uses a
   material-only evaluation (no piece-square tables, so the network learns placement by itself)
   with a small per-game hash noise as tie breaker; every later generation uses the previous network.
2. **Trainer** (own code, written step by step): float training.
3. **Quantization**: float network → integer network embedded in the engine.
4. **Inference** in the engine: incremental accumulators, 128-bit SIMD.
5. Every new network is accepted only after an SPRT against the previous engine version.

## Input features

### Generation 0: 768 inputs

The first data set is small (about 2.5M positions), so generation 0 uses the simple input set:

- `2 colors × 6 pieces (king included) × 64 squares = 768` inputs.
- Two perspectives as below: the black view swaps the colors and mirrors the square with `^ 56`.
- No king-square blocks: a king move is an ordinary incremental update (no accumulator refresh).
- About 768 × 32 ≈ 25k first-layer weights: every weight is seen many times in 2.5M positions.

```csharp
int whiteInd = color * 6 * 64 + piece * 64 + square;
int blackInd = (color ^ 1) * 6 * 64 + piece * 64 + (square ^ 56);
```

### Later generations: HalfKP

With more data the network moves to HalfKP. It can start from the generation 0 weights:
the 768 rows (without the king rows) are copied into every king block.

- HalfKP style: king square × piece (without kings).
  `64 king squares × 2 colors × 5 pieces × 64 squares = 40960` inputs (`NnueNetConfig.Inputs`).
- Kings are not features; the own king's square only selects the feature block.
- Square order a1 = 0; FEN ranks are converted with `^ 56`.
- Two active index lists per position, one per perspective:

```csharp
const int pieceStride = 64;
const int colorStride = 5 * 64;     // 320
const int kingStride  = 2 * 5 * 64; // 640

int whiteInd = whiteKingSq * kingStride + color * colorStride + piece * pieceStride + square;
int blackInd = (blackKingSq ^ 56) * kingStride + (color ^ 1) * colorStride + piece * pieceStride + (square ^ 56);
```

- No king buckets: all 64 king squares have their own rows (rare king squares need enough data:
  first attempt with 20M+ positions).

## Architecture

```
Inputs (40960, sparse) → H1 (accumulator, shared by both perspectives) → CReLU
                       → H2 (WeightsStm · H1[stm] + WeightsNotStm · H1[notStm] + bias) → CReLU
                       → H3 → CReLU
                       → Out (1 neuron, no activation)
```

- **Perspective network, side to move first**: two accumulators (white view, black view);
  H2 takes the side to move's H1 output with `WeightsStm` and the other with `WeightsNotStm`
  (same as concatenating [stm, notStm]). Bias shared.
- No output buckets.
- Initialization (biases zero):

```csharp
H1Layer.Init(random, 0.1f);
H2Layer.Init(random, 1f / MathF.Sqrt(2 * NnueNetConfig.H1NoronCnt));
H3Layer.Init(random, 1f / MathF.Sqrt(NnueNetConfig.H2NoronCnt));
OutputLayer.Init(random, 1f / MathF.Sqrt(NnueNetConfig.H3NoronCnt));
```

- Activation: CReLU `clamp(z, 0, 1)` after H1, H2, H3; derivative 1 for `0 < o < 1`, else 0.

## Data

- Sample: `FEN | score (cp) | result (0 / 0.5 / 1)`, score and result from the **side to move's** view.
  (White-view data: when black is to move, `score = -score`, `result = 1 - result`.)
- Full 6-field FEN.
- Filters (before shuffling, wide thresholds): mate scores, `|score|` above ~2000–3000,
  positions in check, positions whose best move is a capture.
- Amount for generation 0: first gain with 5–20M positions, clear gain with 50–100M (rough estimate);
  the measure is always the match Elo (SPRT).
- Source: **own datagen only** (Ynode.Claude self-play). Decided by the user: no third-party engine data.

## Training

- Loss: `L = (p − t)²`, `p = SigmoidElo(out · Scale)`, `t = λ · SigmoidElo(score) + (1 − λ) · result`.
- Gradient seed:

```csharp
float dOutput = 2f * diff * prediction * (1f - prediction)
              * MathF.Log(10f) / NnueNetConfig.EloK * NnueNetConfig.Scale;
```

- Optimizer: Adam (lr ≈ 1e-3, β1 = 0.9, β2 = 0.999, eps = 1e-8); gradients averaged over the batch.
- Shuffle every epoch, `Random(1)`.
- Clip H2 / H3 / Out weights to `±127 / QB` during training (int8 after quantization).
- Tests: forward smoke test, color/rank mirror symmetry test, finite-difference gradient check.

## Quantization

- Train in float, convert afterwards (quantization-aware training only if the loss is large).
- `QA = 255`, `QB = 64`: H1 weights / biases int16 (× QA); H2 / H3 / Out weights int8 (× QB);
  biases int32 (× QA · QB). Output: `cp = sumOut * Scale / (QA * QB)`.
- Check: cp difference float vs integer on the same positions, then a match between them.

## Inference (engine)

- Two int16 accumulators per position, updated incrementally on make/unmake;
  a king move refreshes that side's accumulator from scratch (features depend on the king square).
- Target CPU has AVX but **no AVX2**: 128-bit vectors (SSE4 / SSSE3 `pmaddubsw` for int8 layers).

## Generation 0 network size

Trained on the same data (2,247,097 training / 240,000 validation positions from about 21k games,
seed 1). Every size overfits after 2–3 epochs (training loss keeps falling, validation loss stops):
the data, not the network, is the limit, so the smallest network wins.

| H1 / H2 / H3 | Best validation loss | Best epoch | Training speed | H2 multiplications |
|---|---|---|---|---|
| 128 / 32 / 32 | 0.0459 | 2 | ~13k positions/s | 8,192 |
| 64 / 16 / 16 | 0.0447 | 2 | ~40k positions/s | 2,048 |
| **32 / 16 / 16** | **0.0439** | 3 | ~49k positions/s | 1,024 |

Decision (user, 2026-12-24): **32 / 16 / 16** for generation 0. With more data (generation 1)
the sizes are measured again; larger networks are expected to win then.

## Values

| Value | Generation 0 |
|---|---|
| H1 / H2 / H3 neurons | 32 / 16 / 16 (see above) |
| OutputScale | 400 |
| EvalK | 154 (fitted to the generation 0 data with `nnuefitk`; 400 fits worse) |
| λ (share of the score in the target) | 0.3 |
| Batch size | 4096 |
| Learning rate | 1e-3, × 0.3 when the validation loss does not improve |
| Epochs | at most 30, stop after 3 epochs without improvement |
| QB (final) | 64 |
