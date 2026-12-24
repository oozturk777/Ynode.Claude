namespace Ynode.Claude;

// Checks the backward pass against numerical derivatives (UCI command "nnuegradcheck <file> [positions]").
//
// For a few random weights of every parameter group:
//   analytic  = the gradient from NnueMath.Backward, summed over the positions,
//   numerical = (L(w + eps) − L(w − eps)) / (2 eps), L = loss summed over the positions.
// Near a CReLU corner (input exactly 0 or 1) the numerical derivative is not defined: if two step
// sizes give different numerical values, the sample is skipped and counted as "corner".
public static class NnueGradCheck
{
    public const int DefaultPositions = 16;
    private const int NetworkSeed = 1;
    private const int SampleSeed = 2;
    private const int SamplesPerGroup = 20;
    private const double Epsilon = 1e-5;
    private const double SmallEpsilon = 1e-6;
    private const double CornerTolerance = 1e-4;    // relative difference of the two numerical values
    private const double PassTolerance = 1e-5;      // relative difference analytic / numerical
    private const double TinyGradient = 1e-10;      // below this both values count as 0

    public static void Run(string path, int positionCount, Action<string> output)
    {
        if (!File.Exists(path))
        {
            output($"info string nnuegradcheck missing file {path}");
            return;
        }

        var positions = new List<TrainingPosition>();
        foreach (string line in File.ReadLines(path))
        {
            if (positions.Count >= positionCount)
            {
                break;
            }

            if (TrainingData.TryParseLine(line, out TrainingPosition position))
            {
                positions.Add(position);
            }

        }

        var net = new NnueNetwork();
        net.Randomize(NetworkSeed);
        var grad = new NnueGradients();

        // Analytic gradients: the same steps as the trainer
        foreach (TrainingPosition position in positions)
        {
            NnueMath.Forward(net, in position, out NnueForward forward);
            double outputGradient = NnueMath.OutputGradient(forward.Output, in position);
            NnueMath.Backward(net, in position, in forward, outputGradient, grad);
        }

        double totalLoss = TotalLoss(net, positions);
        output($"info string nnuegradcheck positions {positions.Count} loss {totalLoss:E6}");

        var random = new Random(SampleSeed);
        var gradGroups = grad.Groups().ToList();
        bool allPassed = true;
        int g = 0;

        foreach ((string name, double[][] rows) in net.Groups())
        {
            double[][] gradRows = gradGroups[g].Rows;
            g++;

            double maxError = 0.0;
            int checkedCount = 0;
            int corners = 0;

            for (int s = 0; s < SamplesPerGroup; s++)
            {
                int row = PickRow(name, rows.Length, positions, random);
                int column = random.Next(rows[row].Length);

                double analytic = gradRows[row][column];
                double numerical = Numerical(net, rows[row], column, Epsilon, positions);
                double numericalSmall = Numerical(net, rows[row], column, SmallEpsilon, positions);

                if (RelativeDifference(numerical, numericalSmall) > CornerTolerance)
                {
                    corners++;
                    continue;
                }

                checkedCount++;
                maxError = Math.Max(maxError, RelativeDifference(analytic, numerical));
            }

            bool passed = maxError < PassTolerance;
            if (!passed)
            {
                allPassed = false;
            }

            output($"info string nnuegradcheck {name,-16} checked {checkedCount,2} corner {corners,2} max relative error {maxError:E2} {(passed ? "ok" : "FAIL")}");
        }

        output($"info string nnuegradcheck {(allPassed ? "PASSED" : "FAILED")}");
    }

    // Input rows: only the rows of pieces on the board have a gradient, so pick one of those
    private static int PickRow(string name, int rowCount, List<TrainingPosition> positions, Random random)
    {
        if (name != "InputWeights")
        {
            return random.Next(rowCount);
        }

        TrainingPosition position = positions[random.Next(positions.Count)];
        int feature = position.Features[random.Next(position.FeatureCount)];
        int perspective = random.Next(Color.Count);
        return NnueConfig.IndexFor(perspective, feature);
    }

    private static double Numerical(NnueNetwork net, double[] row, int column, double epsilon,
                                    List<TrainingPosition> positions)
    {
        double saved = row[column];

        row[column] = saved + epsilon;
        double lossPlus = TotalLoss(net, positions);

        row[column] = saved - epsilon;
        double lossMinus = TotalLoss(net, positions);

        row[column] = saved;
        return (lossPlus - lossMinus) / (2.0 * epsilon);
    }

    private static double TotalLoss(NnueNetwork net, List<TrainingPosition> positions)
    {
        double loss = 0.0;
        foreach (TrainingPosition position in positions)
        {
            NnueMath.Forward(net, in position, out NnueForward forward);
            loss += NnueMath.Loss(forward.Output, in position);
        }

        return loss;
    }

    private static double RelativeDifference(double a, double b)
    {
        double scale = Math.Max(Math.Abs(a), Math.Abs(b));
        if (scale < TinyGradient)
        {
            return 0.0;
        }

        return Math.Abs(a - b) / scale;
    }
}
