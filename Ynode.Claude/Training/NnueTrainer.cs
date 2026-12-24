using System.Diagnostics;

namespace Ynode.Claude;

// Trains the network (UCI command "nnuetrain <data> <network> [maxEpochs] [seed]").
//
// Every epoch: shuffle the training positions, then for every batch of BatchSize positions add up
// the gradients and take one Adam step; at the end the loss on the validation positions.
// The best network (lowest validation loss) is saved as <network>, the latest as <network>.last.
// When the validation loss does not improve, the learning rate is multiplied by LearningRateDrop;
// after Patience epochs in a row without improvement, or after maxEpochs, the training stops.
public static class NnueTrainer
{
    private const int ProgressBatches = 50;     // print progress every this many batches
    private const string LastSuffix = ".last";

    public static void Run(string dataPath, string networkPath, int maxEpochs, int seed, Action<string> output)
    {
        if (!File.Exists(dataPath))
        {
            output($"info string nnuetrain missing file {dataPath}");
            return;
        }

        TrainingData data = TrainingData.Load(dataPath);
        TrainingPosition[] train = data.Train;
        TrainingPosition[] validation = data.Validation;
        output($"info string nnuetrain train {train.Length} validation {validation.Length} batch {NnueConfig.BatchSize} lr {NnueConfig.LearningRate} K {NnueConfig.EvalK} lambda {NnueConfig.Lambda}");

        var net = new NnueNetwork();
        net.Randomize(seed);
        var grad = new NnueGradients();
        var adam = new NnueAdam();
        var random = new Random(seed + 1);

        int[] order = new int[train.Length];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        double learningRate = NnueConfig.LearningRate;
        double bestValidationLoss = ValidationLoss(net, validation);
        int epochsWithoutImprovement = 0;
        output($"info string nnuetrain epoch 0 validation loss {bestValidationLoss:F6}");

        for (int epoch = 1; epoch <= maxEpochs; epoch++)
        {
            var watch = Stopwatch.StartNew();
            Shuffle(order, random);

            double trainLoss = 0.0;
            int batches = (train.Length + NnueConfig.BatchSize - 1) / NnueConfig.BatchSize;

            for (int batch = 0; batch < batches; batch++)
            {
                int first = batch * NnueConfig.BatchSize;
                int count = Math.Min(NnueConfig.BatchSize, train.Length - first);

                grad.Clear();
                for (int i = 0; i < count; i++)
                {
                    TrainingPosition position = train[order[first + i]];

                    // 1. Forward: the network's prediction for this position (layer values and output into forward)
                    NnueMath.Forward(net, in position, out NnueForward forward);

                    // 2. Error: loss and d loss / d output of this position
                    trainLoss += NnueMath.Loss(forward.Output, in position);
                    double outputGradient = NnueMath.OutputGradient(forward.Output, in position);

                    // 3. Backward: outputGradient back through the layers, every weight's share added to grad
                    NnueMath.Backward(net, in position, in forward, outputGradient, grad);
                }

                // 4. Update: every weight one step against the batch's average gradient
                adam.Step(net, grad, count, learningRate);

                if ((batch + 1) % ProgressBatches == 0)
                {
                    long done = (long)first + count;
                    double speed = done / Math.Max(watch.Elapsed.TotalSeconds, 0.001);
                    output($"info string nnuetrain epoch {epoch} positions {done} loss {trainLoss / done:F6} positions/s {speed:F0}");
                }

            }

            trainLoss /= Math.Max(train.Length, 1);
            double validationLoss = ValidationLoss(net, validation);
            watch.Stop();

            NnueFile.Save(net, networkPath + LastSuffix);

            string note;
            if (validationLoss < bestValidationLoss)
            {
                bestValidationLoss = validationLoss;
                epochsWithoutImprovement = 0;
                NnueFile.Save(net, networkPath);
                note = "best, saved";
            }
            else
            {
                epochsWithoutImprovement++;
                learningRate *= NnueConfig.LearningRateDrop;
                note = $"no improvement {epochsWithoutImprovement}, lr now {learningRate:E1}";
            }

            output($"info string nnuetrain epoch {epoch} train loss {trainLoss:F6} validation loss {validationLoss:F6} time {watch.Elapsed.TotalSeconds:F0} s ({note})");

            if (epochsWithoutImprovement >= NnueConfig.Patience)
            {
                output($"info string nnuetrain stopped: {NnueConfig.Patience} epochs without improvement");
                break;
            }

        }

        output($"info string nnuetrain done, best validation loss {bestValidationLoss:F6}, network {networkPath}");
    }

    private static double ValidationLoss(NnueNetwork net, TrainingPosition[] positions)
    {
        double loss = 0.0;
        foreach (TrainingPosition position in positions)
        {
            NnueMath.Forward(net, in position, out NnueForward forward);
            loss += NnueMath.Loss(forward.Output, in position);
        }

        return loss / Math.Max(positions.Length, 1);
    }

    // Fisher–Yates: every order equally likely
    private static void Shuffle(int[] order, Random random)
    {
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

    }
}
