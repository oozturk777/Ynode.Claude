namespace Ynode.Claude;

// Adam optimizer. The two moments have the network's layout too (NnueParameters), so for every
// weight the weight, its gradient, M and V have the same name and place.
//
//   g = gradient / batch size
//   M = Beta1 × M + (1 − Beta1) × g
//   V = Beta2 × V + (1 − Beta2) × g²
//   w = w − lr × (M / (1 − Beta1^t)) / (sqrt(V / (1 − Beta2^t)) + Epsilon)
public sealed class NnueAdam
{
    private const double Beta1 = 0.9;
    private const double Beta2 = 0.999;
    private const double Epsilon = 1e-8;

    private readonly NnueParameters m = new NnueParameters();
    private readonly NnueParameters v = new NnueParameters();
    private long steps;

    public void Step(NnueNetwork net, NnueGradients grad, int batchSize, double learningRate)
    {
        steps++;
        double correction1 = 1.0 - Math.Pow(Beta1, steps);
        double correction2 = 1.0 - Math.Pow(Beta2, steps);

        var netGroups = net.Groups().ToList();
        var gradGroups = grad.Groups().ToList();
        var mGroups = m.Groups().ToList();
        var vGroups = v.Groups().ToList();

        for (int group = 0; group < netGroups.Count; group++)
        {
            double[][] weightRows = netGroups[group].Rows;
            double[][] gradRows = gradGroups[group].Rows;
            double[][] mRows = mGroups[group].Rows;
            double[][] vRows = vGroups[group].Rows;

            for (int row = 0; row < weightRows.Length; row++)
            {
                double[] weights = weightRows[row];
                double[] gradients = gradRows[row];
                double[] mRow = mRows[row];
                double[] vRow = vRows[row];

                for (int i = 0; i < weights.Length; i++)
                {
                    double g = gradients[i] / batchSize;
                    mRow[i] = Beta1 * mRow[i] + (1.0 - Beta1) * g;
                    vRow[i] = Beta2 * vRow[i] + (1.0 - Beta2) * g * g;

                    double mHat = mRow[i] / correction1;
                    double vHat = vRow[i] / correction2;
                    weights[i] -= learningRate * mHat / (Math.Sqrt(vHat) + Epsilon);
                }

            }

        }

        net.ClipHiddenWeights(NnueConfig.HiddenWeightLimit);
    }
}
