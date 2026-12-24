namespace Ynode.Claude;

// The engine's own network, evaluated in float (design: docs/NNUE.md).
// Loaded from the trainer's "YNN0" file (UCI option EvalFile); without a network the engine
// uses the hand-made evaluation.
//
// First version: every evaluation computes the accumulators from scratch (no incremental update);
// a full computation gives exactly the same value for a position whichever way the search reached it.
//
// Same layout and names as the trainer (NnueForward): two H1 accumulators, White (the pieces as
// white sees them) and Black (as black sees them); they do not depend on the side to move, so a
// later incremental version can carry them from move to move. Only H2 picks which one meets
// H2WeightsStm.
public static class NnueEval
{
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

    // Scratch arrays: the engine evaluates on one thread at a time (the search or a test command)
    private static readonly float[] h1WhiteSum = new float[NnueConfig.H1];
    private static readonly float[] h1BlackSum = new float[NnueConfig.H1];
    private static readonly float[] h1WhiteActivated = new float[NnueConfig.H1];
    private static readonly float[] h1BlackActivated = new float[NnueConfig.H1];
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

    // Centipawns from the side to move's point of view
    public static int Evaluate(in Pos pos)
    {
        int score = (int)MathF.Round(Output(in pos) * OutputScale);
        return Math.Clamp(score, -MaxEval, MaxEval);
    }

    // The raw network output (× OutputScale = centipawns); needs a loaded network
    public static float Output(in Pos pos)
    {
        Network net = network!;

        // H1: bias + one row per piece, once from white's and once from black's point of view
        Array.Copy(net.InputBias, h1WhiteSum, NnueConfig.H1);
        Array.Copy(net.InputBias, h1BlackSum, NnueConfig.H1);

        for (int color = 0; color < Color.Count; color++)
        {
            for (int piece = 0; piece < Piece.Count; piece++)
            {
                BitBoard pieces = pos.Pieces(color, piece);
                while (pieces != 0)
                {
                    int square = BitOps.PopLsb(ref pieces);
                    int whiteIndex = NnueConfig.WhiteIndex(color, piece, square);
                    int whiteInput = NnueConfig.IndexFor(Color.White, whiteIndex);
                    int blackInput = NnueConfig.IndexFor(Color.Black, whiteIndex);

                    for (int j = 0; j < NnueConfig.H1; j++)
                    {
                        h1WhiteSum[j] += net.InputWeights[whiteInput][j];
                        h1BlackSum[j] += net.InputWeights[blackInput][j];
                    }

                }

            }

        }

        for (int j = 0; j < NnueConfig.H1; j++)
        {
            h1WhiteActivated[j] = CReLU(h1WhiteSum[j]);
            h1BlackActivated[j] = CReLU(h1BlackSum[j]);
        }

        // H2: the side to move's H1 output meets H2WeightsStm, the other side's H2WeightsNotStm; one bias
        float[] stmActivated;
        float[] notStmActivated;
        if (pos.SideToMove == Color.White)
        {
            stmActivated = h1WhiteActivated;
            notStmActivated = h1BlackActivated;
        }
        else
        {
            stmActivated = h1BlackActivated;
            notStmActivated = h1WhiteActivated;
        }

        for (int i = 0; i < NnueConfig.H2; i++)
        {
            float sum = net.H2Bias[i];
            for (int j = 0; j < NnueConfig.H1; j++)
            {
                sum += net.H2WeightsStm[i][j] * stmActivated[j];
                sum += net.H2WeightsNotStm[i][j] * notStmActivated[j];
            }

            h2Activated[i] = CReLU(sum);
        }

        // H3
        for (int i = 0; i < NnueConfig.H3; i++)
        {
            float sum = net.H3Bias[i];
            for (int j = 0; j < NnueConfig.H2; j++)
            {
                sum += net.H3Weights[i][j] * h2Activated[j];
            }

            h3Activated[i] = CReLU(sum);
        }

        // Output
        float output = net.OutputBias;
        for (int j = 0; j < NnueConfig.H3; j++)
        {
            output += net.OutputWeights[j] * h3Activated[j];
        }

        return output;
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
