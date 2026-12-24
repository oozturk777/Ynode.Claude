namespace Ynode.Claude;

// The network's weights in floating point, as they are trained (layout: NnueParameters).
// The engine loads them from the network file (NnueEval).
public sealed class NnueNetwork : NnueParameters
{
    // Random start: uniform in ±limit, biases 0.
    // Input layer: about 17 inputs are active per perspective, the limit keeps most H1 values inside 0..1.
    // Hidden layers: He uniform, sqrt(6 / inputs of the layer).
    public void Randomize(int seed)
    {
        var random = new Random(seed);

        double inputLimit = Math.Sqrt(1.0 / NnueConfig.MaxPieces);
        double h2Limit = Math.Sqrt(6.0 / (2 * NnueConfig.H1));
        double h3Limit = Math.Sqrt(6.0 / NnueConfig.H2);
        double outputLimit = Math.Sqrt(6.0 / NnueConfig.H3);

        Fill(InputWeights, random, inputLimit);
        Fill(H2WeightsStm, random, h2Limit);
        Fill(H2WeightsNotStm, random, h2Limit);
        Fill(H3Weights, random, h3Limit);
        Fill(new[] { OutputWeights }, random, outputLimit);

        Array.Clear(InputBias);
        Array.Clear(H2Bias);
        Array.Clear(H3Bias);
        Array.Clear(OutputBias);
    }

    // Keeps the weights that become int8 in the engine (H2, H3, output) inside ±limit
    public void ClipHiddenWeights(double limit)
    {
        Clip(H2WeightsStm, limit);
        Clip(H2WeightsNotStm, limit);
        Clip(H3Weights, limit);
        Clip(new[] { OutputWeights }, limit);
    }

    private static void Clip(double[][] rows, double limit)
    {
        foreach (double[] row in rows)
        {
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = Math.Clamp(row[i], -limit, limit);
            }

        }

    }

    private static void Fill(double[][] rows, Random random, double limit)
    {
        foreach (double[] row in rows)
        {
            for (int i = 0; i < row.Length; i++)
            {
                row[i] = (random.NextDouble() * 2.0 - 1.0) * limit;
            }

        }

    }
}
