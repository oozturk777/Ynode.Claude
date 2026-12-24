using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Ynode.Claude;

// The H1 sums (bias + the rows of the pieces on the board, before CReLU) of one position,
// once as white sees the board and once as black sees it. They do not depend on the side to move.
// The search keeps one per ply: a move changes only the rows of the 2-4 pieces it moves,
// so the child's accumulator is the parent's plus and minus those rows (NnueEval.Update).
public struct NnueAccumulator
{
    public NnueH1Floats White;
    public NnueH1Floats Black;
}

// The engine's own network, evaluated in float (design: docs/NNUE.md).
// Loaded from the trainer's "YNN0" file (UCI option EvalFile); without a network the engine
// uses the hand-made evaluation.
//
// Two ways to get the H1 accumulators:
//   - Refresh: from scratch, from the pieces on the board (the search root, and Evaluate(in Pos)),
//   - Update:  from the parent's accumulator and the move (every move in the search).
// The layers after H1 are the same for both (Output(ref NnueAccumulator, sideToMove)).
//
// SSE2: a 128-bit register (Vector128<float>) holds 4 floats. The x86 instructions are called directly
// through Sse2 (the float instructions come from its base class Sse):
//   LoadVector128 / Store (movups), Add (addps), Subtract (subps), Multiply (mulps),
//   Min (minps), Max (maxps), MoveHighToLow (movhlps), Shuffle (shufps).
// Every x64 CPU has SSE2 (no SSE3/SSE4, no AVX/AVX2).
// The layer sizes are multiples of 4 (SizeCheck).
//
// Same layout and names as the trainer (NnueForward): two H1 accumulators, White and Black;
// only H2 picks which one meets H2WeightsStm.
public static class NnueEval
{
    // Floats in one SSE2 register (Vector128<float>.Count)
    public const int FloatsPerVector = 4;

    // shufps control byte: element 1 into all 4 elements (2 bits per element: 01 01 01 01)
    private const byte BroadcastElement1 = 0x55;

    // CReLU limits, 4 at a time
    private static readonly Vector128<float> Zeros = Vector128<float>.Zero;
    private static readonly Vector128<float> Ones = Vector128.Create(1.0f);

    // Keeps network scores clear of the mate scores
    private const int MaxEval = Searcher.MateBound - 1;

    private static readonly float OutputScale = (float)NnueConfig.OutputScale;

    private sealed class Network
    {
        public float[][] InputWeights = Array.Empty<float[]>();
        public float[] InputBias = Array.Empty<float>();
        public float[][] H2WeightsStm = Array.Empty<float[]>();
        public float[][] H2WeightsNotStm = Array.Empty<float[]>();
        public float[] H2Bias = Array.Empty<float>();
        public float[][] H3Weights = Array.Empty<float[]>();
        public float[] H3Bias = Array.Empty<float>();
        public float[] OutputWeights = Array.Empty<float>();
        public float OutputBias;
    }

    private static Network? network;

    // Scratch values: the engine evaluates on one thread at a time (the search or a test command)
    private static NnueAccumulator scratchAccumulator;   // Evaluate(in Pos), Output(in Pos)
    private static readonly float[] h1StmActivated = new float[NnueConfig.H1];
    private static readonly float[] h1NotStmActivated = new float[NnueConfig.H1];
    private static readonly float[] h2Activated = new float[NnueConfig.H2];
    private static readonly float[] h3Activated = new float[NnueConfig.H3];

    public static bool IsLoaded => network != null;

    // Reads a YNN0 file; throws if the file is missing or does not fit this build
    public static void Load(string path)
    {
        NnueNetwork trained = NnueFile.Load(path);

        network = new Network
        {
            InputWeights = ToFloat(trained.InputWeights),
            InputBias = ToFloat(trained.InputBias),
            H2WeightsStm = ToFloat(trained.H2WeightsStm),
            H2WeightsNotStm = ToFloat(trained.H2WeightsNotStm),
            H2Bias = ToFloat(trained.H2Bias),
            H3Weights = ToFloat(trained.H3Weights),
            H3Bias = ToFloat(trained.H3Bias),
            OutputWeights = ToFloat(trained.OutputWeights),
            OutputBias = (float)trained.OutputBias[0]
        };
    }

    public static void Unload()
    {
        network = null;
    }

    // Centipawns from the side to move's point of view, accumulators computed from scratch
    public static int Evaluate(in Pos pos)
    {
        Refresh(in pos, ref scratchAccumulator);
        return Evaluate(ref scratchAccumulator, pos.SideToMove);
    }

    // Centipawns from the side to move's point of view, from ready accumulators (the search)
    public static int Evaluate(ref NnueAccumulator accumulator, int sideToMove)
    {
        int score = (int)MathF.Round(Output(ref accumulator, sideToMove) * OutputScale);
        return Math.Clamp(score, -MaxEval, MaxEval);
    }

    // The raw network output (× OutputScale = centipawns), accumulators computed from scratch
    public static float Output(in Pos pos)
    {
        Refresh(in pos, ref scratchAccumulator);
        return Output(ref scratchAccumulator, pos.SideToMove);
    }

    // H1 from scratch: bias + one row per piece, once from white's and once from black's point of view
    public static void Refresh(in Pos pos, ref NnueAccumulator accumulator)
    {
        Network net = network!;

        for (int j = 0; j < NnueConfig.H1; j++)
        {
            accumulator.White[j] = net.InputBias[j];
            accumulator.Black[j] = net.InputBias[j];
        }

        for (int color = 0; color < Color.Count; color++)
        {
            for (int piece = 0; piece < Piece.Count; piece++)
            {
                BitBoard pieces = pos.Pieces(color, piece);
                while (pieces != 0)
                {
                    int square = BitOps.PopLsb(ref pieces);
                    AddPiece(net, ref accumulator, color, piece, square);
                }

            }

        }

    }

    // The child's accumulator after 'move', played by 'us' in the parent's position.
    // Only the rows of the pieces that move change (at most 2 removed, 2 added).
    public static void Update(in NnueAccumulator parent, ref NnueAccumulator child, Move move, int us)
    {
        Network net = network!;
        int them = us ^ 1;

        child = parent;

        if (move.IsCapture)
        {
            SubPiece(net, ref child, them, move.CapturedPiece, Pos.CapturedSquare(move, us));
        }

        SubPiece(net, ref child, us, move.MovingPiece, move.From);

        if (move.IsPromotion)
        {
            AddPiece(net, ref child, us, move.PromotionPiece, move.To);
        }
        else
        {
            AddPiece(net, ref child, us, move.MovingPiece, move.To);
        }

        if (move.Flag == MoveFlag.ShortCastle || move.Flag == MoveFlag.LongCastle)
        {
            Pos.CastlingRookSquares(move.To, out int rookFrom, out int rookTo);
            SubPiece(net, ref child, us, Piece.Rook, rookFrom);
            AddPiece(net, ref child, us, Piece.Rook, rookTo);
        }

    }

    // The layers after H1: CReLU, H2 (stm / notStm weights), H3, output
    public static float Output(ref NnueAccumulator accumulator, int sideToMove)
    {
        Network net = network!;

        // H1 activation: the side to move's accumulator meets H2WeightsStm, the other one H2WeightsNotStm
        if (sideToMove == Color.White)
        {
            Activate(ref accumulator.White, h1StmActivated);
            Activate(ref accumulator.Black, h1NotStmActivated);
        }
        else
        {
            Activate(ref accumulator.Black, h1StmActivated);
            Activate(ref accumulator.White, h1NotStmActivated);
        }

        // H2: one bias
        for (int i = 0; i < NnueConfig.H2; i++)
        {
            float sum = net.H2Bias[i]
                        + Dot(net.H2WeightsStm[i], h1StmActivated, NnueConfig.H1)
                        + Dot(net.H2WeightsNotStm[i], h1NotStmActivated, NnueConfig.H1);
            h2Activated[i] = CReLU(sum);
        }

        // H3
        for (int i = 0; i < NnueConfig.H3; i++)
        {
            float sum = net.H3Bias[i] + Dot(net.H3Weights[i], h2Activated, NnueConfig.H2);
            h3Activated[i] = CReLU(sum);
        }

        // Output
        return net.OutputBias + Dot(net.OutputWeights, h3Activated, NnueConfig.H3);
    }

    // Adds the piece's input row to both accumulators
    private static void AddPiece(Network net, ref NnueAccumulator accumulator, int color, int piece, int square)
    {
        int whiteIndex = NnueConfig.WhiteIndex(color, piece, square);
        AddRow(ref accumulator.White, net.InputWeights[NnueConfig.IndexFor(Color.White, whiteIndex)]);
        AddRow(ref accumulator.Black, net.InputWeights[NnueConfig.IndexFor(Color.Black, whiteIndex)]);
    }

    // Subtracts the piece's input row from both accumulators
    private static void SubPiece(Network net, ref NnueAccumulator accumulator, int color, int piece, int square)
    {
        int whiteIndex = NnueConfig.WhiteIndex(color, piece, square);
        SubRow(ref accumulator.White, net.InputWeights[NnueConfig.IndexFor(Color.White, whiteIndex)]);
        SubRow(ref accumulator.Black, net.InputWeights[NnueConfig.IndexFor(Color.Black, whiteIndex)]);
    }

    // The loops below pin their arrays with 'fixed' (SSE2 loads and stores take pointers).

    // sum += row, 4 floats at a time
    private static unsafe void AddRow(ref NnueH1Floats sum, float[] row)
    {
        fixed (float* sumPointer = &sum[0])
        fixed (float* rowPointer = row)
        {
            for (int j = 0; j < NnueConfig.H1; j += FloatsPerVector)
            {
                Sse2.Store(sumPointer + j, Sse2.Add(Sse2.LoadVector128(sumPointer + j), Sse2.LoadVector128(rowPointer + j)));
            }

        }

    }

    // sum -= row, 4 floats at a time
    private static unsafe void SubRow(ref NnueH1Floats sum, float[] row)
    {
        fixed (float* sumPointer = &sum[0])
        fixed (float* rowPointer = row)
        {
            for (int j = 0; j < NnueConfig.H1; j += FloatsPerVector)
            {
                Sse2.Store(sumPointer + j, Sse2.Subtract(Sse2.LoadVector128(sumPointer + j), Sse2.LoadVector128(rowPointer + j)));
            }

        }

    }

    // activated = CReLU(sum) = min(max(sum, 0), 1), 4 floats at a time
    private static unsafe void Activate(ref NnueH1Floats sum, float[] activated)
    {
        fixed (float* sumPointer = &sum[0])
        fixed (float* activatedPointer = activated)
        {
            for (int j = 0; j < NnueConfig.H1; j += FloatsPerVector)
            {
                Sse2.Store(activatedPointer + j, Sse2.Min(Sse2.Max(Sse2.LoadVector128(sumPointer + j), Zeros), Ones));
            }

        }

    }

    // weights · values over 'count' floats: 4 products at a time (mulps) added into 4 partial sums (addps),
    // then the 4 partial sums added up: high half onto low half (movhlps), then element 1 onto element 0 (shufps).
    // (Sse41.DotProduct, dpps, does a 4-float dot product in one instruction, but measured 2× slower here.)
    private static unsafe float Dot(float[] weights, float[] values, int count)
    {
        Vector128<float> sum = Zeros;

        fixed (float* weightsPointer = weights)
        fixed (float* valuesPointer = values)
        {
            for (int j = 0; j < count; j += FloatsPerVector)
            {
                sum = Sse2.Add(sum, Sse2.Multiply(Sse2.LoadVector128(weightsPointer + j), Sse2.LoadVector128(valuesPointer + j)));
            }

        }

        sum = Sse2.Add(sum, Sse2.MoveHighToLow(sum, sum));                        // (s0+s2, s1+s3, ...)
        sum = Sse2.AddScalar(sum, Sse2.Shuffle(sum, sum, BroadcastElement1));   // element 0: s0+s2+s1+s3
        return sum.ToScalar();
    }

    private static float CReLU(float x)
    {
        return Math.Min(Math.Max(x, 0.0f), 1.0f);
    }

    private static float[] ToFloat(double[] values)
    {
        var result = new float[values.Length];
        for (int i = 0; i < values.Length; i++)
        {
            result[i] = (float)values[i];
        }

        return result;
    }

    private static float[][] ToFloat(double[][] rows)
    {
        var result = new float[rows.Length][];
        for (int i = 0; i < rows.Length; i++)
        {
            result[i] = ToFloat(rows[i]);
        }

        return result;
    }
}
