# Ynode.Claude – NNUE design

The engine's own network: own data (own self-play), own trainer, own inference.
No third-party network or third-party engine data is used for training.

Status: design. Decisions below come from the user's NNUE discussion; open values are marked.

## Pipeline

1. **Datagen** (engine command): self-play of Ynode.Claude itself. Generation 0 uses the hand-made
   evaluation (material + piece-square tables); every later generation uses the previous network.
2. **Trainer** (own code, written step by step): float training.
3. **Quantization**: float network → integer network embedded in the engine.
4. **Inference** in the engine: incremental accumulators, 128-bit SIMD.
5. Every new network is accepted only after an SPRT against the previous engine version.

## Input features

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

## Open values

| Value | Proposal (not decided) |
|---|---|
| H1 / H2 / H3 neurons | 256 / 32 / 32 |
| Scale, EloK | 400, 400 |
| λ | 0.75 |
| Batch size | 16384 |
| Learning rate | 1e-3, decaying |
| Epochs | 15–20 |
| QB (final) | 64 |
