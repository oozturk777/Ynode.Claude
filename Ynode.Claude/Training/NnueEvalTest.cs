using System.Diagnostics;

namespace Ynode.Claude;

// Checks the engine's float network against the trainer (UCI command "nnueevaltest <network> <data> [positions]"):
//   1. trainer: the engine's output (float, from Pos bitboards) against the trainer's Forward
//               (double, from the data line), in centipawns: largest difference, and how many
//               rounded scores differ,
//   2. mirror:  the color-swapped, mirrored position must get the same evaluation,
//   3. speed:   evaluations per second.
// The command loads the network for the test and unloads it at the end.
public static class NnueEvalTest
{
    public const int DefaultPositions = 10 * 1000;
    private const int MaxReportedErrors = 5;
    private const double SpeedSeconds = 2.0;

    public static void Run(string networkPath, string dataPath, int positionCount, Action<string> output)
    {
        if (!File.Exists(networkPath) || !File.Exists(dataPath))
        {
            output("info string nnueevaltest missing file");
            return;
        }

        NnueNetwork trainerNet = NnueFile.Load(networkPath);
        NnueEval.Load(networkPath);

        var positions = new List<Pos>();
        double maxDifference = 0.0;
        int roundedDifferent = 0;
        int mirrorErrors = 0;
        long absScoreSum = 0;

        foreach (string line in File.ReadLines(dataPath).Take(positionCount))
        {
            if (!TrainingData.TryParseLine(line, out TrainingPosition position))
            {
                continue;
            }

            var pos = new Pos(line.Split('|')[0].Trim());
            positions.Add(pos);

            NnueMath.Forward(trainerNet, in position, out NnueForward forward);
            double trainerCp = forward.Output * NnueConfig.OutputScale;
            double engineCp = NnueEval.Output(in pos) * NnueConfig.OutputScale;
            maxDifference = Math.Max(maxDifference, Math.Abs(trainerCp - engineCp));

            int engineScore = NnueEval.Evaluate(in pos);
            absScoreSum += Math.Abs(engineScore);
            if ((int)Math.Round(trainerCp) != engineScore)
            {
                roundedDifferent++;
            }

            var mirrored = new Pos(NnueTest.MirrorLine(line).Split('|')[0].Trim());
            if (NnueEval.Evaluate(in mirrored) != engineScore)
            {
                mirrorErrors++;
                if (mirrorErrors <= MaxReportedErrors)
                {
                    output($"info string nnueevaltest mirror mismatch: {line.Split('|')[0].Trim()}");
                }

            }

        }

        int count = Math.Max(positions.Count, 1);
        output($"info string nnueevaltest positions {positions.Count} max difference to trainer {maxDifference:F4} cp, rounded scores different {roundedDifferent}");
        output($"info string nnueevaltest mirror errors {mirrorErrors}, |eval| avg {absScoreSum / count} cp");

        // Speed: evaluate the positions again and again for a while
        long evaluations = 0;
        long checksum = 0;
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < SpeedSeconds)
        {
            foreach (Pos pos in positions)
            {
                checksum += NnueEval.Evaluate(in pos);
                evaluations++;
            }

        }

        watch.Stop();
        output($"info string nnueevaltest speed {evaluations / watch.Elapsed.TotalSeconds:F0} evaluations/s (checksum {checksum})");

        NnueEval.Unload();
    }
}
