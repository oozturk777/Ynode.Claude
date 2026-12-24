namespace Ynode.Claude;

// Finds the K that turns the data's scores into win probabilities best (UCI command "nnuefitk <file>"):
//   K = argmin mean (sigmoid(score / K) − result)²   over the training positions.
// First a coarse scan, then a fine scan around the best coarse value. The result goes into
// NnueConfig.EvalK by hand.
public static class NnueFitK
{
    private const int CoarseMin = 100;
    private const int CoarseMax = 1500;
    private const int CoarseStep = 50;
    private const int FineStep = 1;

    public static void Run(string path, Action<string> output)
    {
        if (!File.Exists(path))
        {
            output($"info string nnuefitk missing file {path}");
            return;
        }

        TrainingData data = TrainingData.Load(path);
        TrainingPosition[] positions = data.Train;

        int bestK = CoarseMin;
        double bestError = double.MaxValue;

        for (int k = CoarseMin; k <= CoarseMax; k += CoarseStep)
        {
            double error = MeanError(positions, k);
            if (error < bestError)
            {
                bestError = error;
                bestK = k;
            }

        }

        int fineMin = Math.Max(FineStep, bestK - CoarseStep);
        int fineMax = bestK + CoarseStep;
        for (int k = fineMin; k <= fineMax; k += FineStep)
        {
            double error = MeanError(positions, k);
            if (error < bestError)
            {
                bestError = error;
                bestK = k;
            }

        }

        double currentError = MeanError(positions, NnueConfig.EvalK);
        output($"info string nnuefitk positions {positions.Length} best K {bestK} error {bestError:F6} (current K {NnueConfig.EvalK} error {currentError:F6})");
    }

    private static double MeanError(TrainingPosition[] positions, double k)
    {
        double sum = 0.0;
        foreach (TrainingPosition position in positions)
        {
            double predicted = NnueMath.Sigmoid(position.Score / k);
            double result = position.Result / (double)TrainingPosition.ResultWin;
            double error = predicted - result;
            sum += error * error;
        }

        return sum / Math.Max(positions.Length, 1);
    }
}
