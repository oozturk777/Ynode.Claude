namespace Ynode.Claude;

// One number for every weight and bias of the network, in the network's layout.
// Base of the weights (NnueNetwork) and of their gradients (NnueGradients); Adam's two moments use
// it directly. The layout is defined only here, so every weight and its gradient, M and V always have
// the same name and place.
//
//   input (768, sparse) --InputWeights--> H1 (two accumulators: side to move, other side)
//   H1 stm --H2WeightsStm--+
//                          +--> H2 --H3Weights--> H3 --OutputWeights--> output
//   H1 notStm --H2WeightsNotStm--+
//
// Matrices are stored as rows: Weights[to][from]; InputWeights[input][H1] (one row per input,
// so an active input adds one row to the accumulator).
public class NnueParameters
{
    public readonly double[][] InputWeights = NewMatrix(NnueConfig.Inputs, NnueConfig.H1);
    public readonly double[] InputBias = new double[NnueConfig.H1];

    public readonly double[][] H2WeightsStm = NewMatrix(NnueConfig.H2, NnueConfig.H1);
    public readonly double[][] H2WeightsNotStm = NewMatrix(NnueConfig.H2, NnueConfig.H1);
    public readonly double[] H2Bias = new double[NnueConfig.H2];

    public readonly double[][] H3Weights = NewMatrix(NnueConfig.H3, NnueConfig.H2);
    public readonly double[] H3Bias = new double[NnueConfig.H3];

    public readonly double[] OutputWeights = new double[NnueConfig.H3];
    public readonly double[] OutputBias = new double[1];   // one value; an array so every parameter is in a row

    // Every parameter as named groups of rows (same order in every instance)
    public IEnumerable<(string Name, double[][] Rows)> Groups()
    {
        yield return ("InputWeights", InputWeights);
        yield return ("InputBias", new[] { InputBias });
        yield return ("H2WeightsStm", H2WeightsStm);
        yield return ("H2WeightsNotStm", H2WeightsNotStm);
        yield return ("H2Bias", new[] { H2Bias });
        yield return ("H3Weights", H3Weights);
        yield return ("H3Bias", new[] { H3Bias });
        yield return ("OutputWeights", new[] { OutputWeights });
        yield return ("OutputBias", new[] { OutputBias });
    }

    // All values to 0 (used for the gradients before every batch)
    public void Clear()
    {
        foreach ((string _, double[][] rows) in Groups())
        {
            foreach (double[] row in rows)
            {
                Array.Clear(row);
            }

        }

    }

    private static double[][] NewMatrix(int rows, int columns)
    {
        var matrix = new double[rows][];
        for (int i = 0; i < rows; i++)
        {
            matrix[i] = new double[columns];
        }

        return matrix;
    }
}
