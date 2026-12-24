namespace Ynode.Claude;

// Forward pass, loss and backward pass of the network for one position (plain loops: this is the
// reference version; a faster one must give the same numbers).
//
//   p    = sigmoid(output × OutputScale / EvalK)                      predicted win probability
//   t    = Lambda × sigmoid(score / EvalK) + (1 − Lambda) × result     target
//   loss = (p − t)²
//
// Training one position:  Forward(...)  →  Loss / OutputGradient(forward.Output)  →  Backward(...)
public static class NnueMath
{
    public static double Sigmoid(double x)
    {
        return 1.0 / (1.0 + Math.Exp(-x));
    }

    // Clipped ReLU: 0 below 0, 1 above 1
    public static double CReLU(double x)
    {
        return Math.Min(Math.Max(x, 0.0), 1.0);
    }

    // Derivative of CReLU: 1 inside 0..1, 0 outside
    public static double CReLUDerivative(double x)
    {
        if (x > 0.0 && x < 1.0)
        {
            return 1.0;
        }

        return 0.0;
    }

    public static double Target(in TrainingPosition position)
    {
        double scoreProbability = Sigmoid(position.Score / NnueConfig.EvalK);
        double result = position.Result / (double)TrainingPosition.ResultWin;
        return NnueConfig.Lambda * scoreProbability + (1.0 - NnueConfig.Lambda) * result;
    }

    // Fills forward with the layer values and the network output
    // (forward.Output × OutputScale = centipawns, side to move's view)
    public static void Forward(NnueNetwork net, in TrainingPosition position, out NnueForward forward)
    {
        forward = new NnueForward();

        // H1: bias + one row per piece, once from white's and once from black's point of view
        for (int j = 0; j < NnueConfig.H1; j++)
        {
            forward.H1WhiteSum[j] = net.InputBias[j];
            forward.H1BlackSum[j] = net.InputBias[j];
        }

        for (int f = 0; f < position.FeatureCount; f++)
        {
            int whiteInput = NnueConfig.IndexFor(Color.White, position.Features[f]);
            int blackInput = NnueConfig.IndexFor(Color.Black, position.Features[f]);

            for (int j = 0; j < NnueConfig.H1; j++)
            {
                forward.H1WhiteSum[j] += net.InputWeights[whiteInput][j];
                forward.H1BlackSum[j] += net.InputWeights[blackInput][j];
            }

        }

        for (int j = 0; j < NnueConfig.H1; j++)
        {
            forward.H1WhiteActivated[j] = CReLU(forward.H1WhiteSum[j]);
            forward.H1BlackActivated[j] = CReLU(forward.H1BlackSum[j]);
        }

        // H2: the side to move's H1 output meets H2WeightsStm, the other side's H2WeightsNotStm; one bias.
        // References to the accumulators (no copy): white's first, swapped when black is to move.
        ref NnueH1Values stmActivated = ref forward.H1WhiteActivated;
        ref NnueH1Values notStmActivated = ref forward.H1BlackActivated;
        if (!position.WhiteToMove)
        {
            stmActivated = ref forward.H1BlackActivated;
            notStmActivated = ref forward.H1WhiteActivated;
        }

        for (int i = 0; i < NnueConfig.H2; i++)
        {
            double sum = net.H2Bias[i];
            for (int j = 0; j < NnueConfig.H1; j++)
            {
                sum += net.H2WeightsStm[i][j] * stmActivated[j];
                sum += net.H2WeightsNotStm[i][j] * notStmActivated[j];
            }

            forward.H2Sum[i] = sum;
            forward.H2Activated[i] = CReLU(sum);
        }

        // H3
        for (int i = 0; i < NnueConfig.H3; i++)
        {
            double sum = net.H3Bias[i];
            for (int j = 0; j < NnueConfig.H2; j++)
            {
                sum += net.H3Weights[i][j] * forward.H2Activated[j];
            }

            forward.H3Sum[i] = sum;
            forward.H3Activated[i] = CReLU(sum);
        }

        // Output
        double output = net.OutputBias[0];
        for (int j = 0; j < NnueConfig.H3; j++)
        {
            output += net.OutputWeights[j] * forward.H3Activated[j];
        }

        forward.Output = output;
    }

    // Predicted win probability of the side to move
    public static double Probability(double output)
    {
        return Sigmoid(output * NnueConfig.OutputScale / NnueConfig.EvalK);
    }

    // Loss of one position: (p − t)²
    public static double Loss(double output, in TrainingPosition position)
    {
        double error = Probability(output) - Target(in position);
        return error * error;
    }

    // d loss / d output of one position: how much the loss changes when the output grows a little
    //   loss = (p − t)², p = sigmoid(output × OutputScale / EvalK)
    //   d loss / d output = 2 (p − t) × p (1 − p) × OutputScale / EvalK
    public static double OutputGradient(double output, in TrainingPosition position)
    {
        double p = Probability(output);
        double error = p - Target(in position);
        return 2.0 * error * p * (1.0 - p) * NnueConfig.OutputScale / NnueConfig.EvalK;
    }

    // Backward pass of one position: spreads outputGradient back through the layers and ADDS every
    // weight's share to grad. Uses the layer values Forward left in forward for the same position.
    public static void Backward(NnueNetwork net, in TrainingPosition position, in NnueForward forward,
                                double outputGradient, NnueGradients grad)
    {
        // The gradient of every layer's Sum, from the output down to H1 (starts at 0)
        var backward = new NnueBackward();

        // Output layer
        grad.OutputBias[0] += outputGradient;
        for (int j = 0; j < NnueConfig.H3; j++)
        {
            grad.OutputWeights[j] += outputGradient * forward.H3Activated[j];
            backward.H3SumGradient[j] = outputGradient * net.OutputWeights[j] * CReLUDerivative(forward.H3Sum[j]);
        }

        // H3 layer
        for (int i = 0; i < NnueConfig.H3; i++)
        {
            if (backward.H3SumGradient[i] == 0.0)
            {
                continue;
            }

            grad.H3Bias[i] += backward.H3SumGradient[i];
            for (int j = 0; j < NnueConfig.H2; j++)
            {
                grad.H3Weights[i][j] += backward.H3SumGradient[i] * forward.H2Activated[j];
                backward.H2SumGradient[j] += backward.H3SumGradient[i] * net.H3Weights[i][j];
            }

        }

        for (int j = 0; j < NnueConfig.H2; j++)
        {
            backward.H2SumGradient[j] *= CReLUDerivative(forward.H2Sum[j]);
        }

        // H2 layer: the same side to move choice as in Forward (references, white's first)
        ref readonly NnueH1Values stmActivated = ref forward.H1WhiteActivated;
        ref readonly NnueH1Values notStmActivated = ref forward.H1BlackActivated;
        ref NnueH1Values stmSumGradient = ref backward.H1WhiteSumGradient;
        ref NnueH1Values notStmSumGradient = ref backward.H1BlackSumGradient;
        if (!position.WhiteToMove)
        {
            stmActivated = ref forward.H1BlackActivated;
            notStmActivated = ref forward.H1WhiteActivated;
            stmSumGradient = ref backward.H1BlackSumGradient;
            notStmSumGradient = ref backward.H1WhiteSumGradient;
        }

        for (int i = 0; i < NnueConfig.H2; i++)
        {
            if (backward.H2SumGradient[i] == 0.0)
            {
                continue;
            }

            grad.H2Bias[i] += backward.H2SumGradient[i];
            for (int j = 0; j < NnueConfig.H1; j++)
            {
                grad.H2WeightsStm[i][j] += backward.H2SumGradient[i] * stmActivated[j];
                grad.H2WeightsNotStm[i][j] += backward.H2SumGradient[i] * notStmActivated[j];
                stmSumGradient[j] += backward.H2SumGradient[i] * net.H2WeightsStm[i][j];
                notStmSumGradient[j] += backward.H2SumGradient[i] * net.H2WeightsNotStm[i][j];
            }

        }

        for (int j = 0; j < NnueConfig.H1; j++)
        {
            backward.H1WhiteSumGradient[j] *= CReLUDerivative(forward.H1WhiteSum[j]);
            backward.H1BlackSumGradient[j] *= CReLUDerivative(forward.H1BlackSum[j]);
        }

        // H1 layer: the bias is in both accumulators; only the rows of the pieces on the board change
        for (int j = 0; j < NnueConfig.H1; j++)
        {
            grad.InputBias[j] += backward.H1WhiteSumGradient[j] + backward.H1BlackSumGradient[j];
        }

        for (int f = 0; f < position.FeatureCount; f++)
        {
            int whiteInput = NnueConfig.IndexFor(Color.White, position.Features[f]);
            int blackInput = NnueConfig.IndexFor(Color.Black, position.Features[f]);

            for (int j = 0; j < NnueConfig.H1; j++)
            {
                grad.InputWeights[whiteInput][j] += backward.H1WhiteSumGradient[j];
                grad.InputWeights[blackInput][j] += backward.H1BlackSumGradient[j];
            }

        }

    }
}
