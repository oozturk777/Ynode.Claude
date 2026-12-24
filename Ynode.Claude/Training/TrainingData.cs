using System.Globalization;

namespace Ynode.Claude;

// One training position. Score and result are from the side to move's point of view
// (the data file stores white's view; the loader turns them around when black is to move).
public struct TrainingPosition
{
    public InlineArray32<ushort> Features;   // white-view input indices of the pieces on the board
    public byte FeatureCount;                // how many entries of Features are used
    public bool WhiteToMove;
    public short Score;                      // centipawns, side to move's view
    public byte Result;                      // side to move's view: 2 win, 1 draw, 0 loss

    public const int ResultWin = 2;
    public const int ResultDraw = 1;
    public const int ResultLoss = 0;
}

// The whole data set in memory, split into training and validation positions.
// Validation: every ValidationEvery-th block of ValidationBlockLines lines. The lines of one game
// are next to each other in the file, so a game almost never ends up on both sides.
public sealed class TrainingData
{
    public const int ValidationBlockLines = 10 * 1000;
    public const int ValidationEvery = 10;

    private const char FieldSeparator = '|';
    private const int FieldCount = 3;   // fen | score | result

    public TrainingPosition[] Train = Array.Empty<TrainingPosition>();
    public TrainingPosition[] Validation = Array.Empty<TrainingPosition>();
    public long Malformed;

    public static bool IsValidationLine(long lineIndex)
    {
        return lineIndex / ValidationBlockLines % ValidationEvery == ValidationEvery - 1;
    }

    // Two passes: the first counts the lines, so the arrays are allocated once with the right size
    public static TrainingData Load(string path)
    {
        long lines = 0;
        long validationLines = 0;
        foreach (string _ in File.ReadLines(path))
        {
            if (IsValidationLine(lines))
            {
                validationLines++;
            }

            lines++;
        }

        var data = new TrainingData
        {
            Train = new TrainingPosition[lines - validationLines],
            Validation = new TrainingPosition[validationLines]
        };

        int trainCount = 0;
        int validationCount = 0;
        long lineIndex = 0;
        foreach (string line in File.ReadLines(path))
        {
            bool validation = IsValidationLine(lineIndex);
            lineIndex++;

            if (!TryParseLine(line, out TrainingPosition position))
            {
                data.Malformed++;
                continue;
            }

            if (validation)
            {
                data.Validation[validationCount] = position;
                validationCount++;
            }
            else
            {
                data.Train[trainCount] = position;
                trainCount++;
            }

        }

        // Malformed lines leave unused slots at the end
        Array.Resize(ref data.Train, trainCount);
        Array.Resize(ref data.Validation, validationCount);
        return data;
    }

    // "<fen> | <score> | <result>", score and result from white's point of view
    public static bool TryParseLine(string line, out TrainingPosition position)
    {
        position = new TrainingPosition();

        string[] fields = line.Split(FieldSeparator);
        if (fields.Length != FieldCount)
        {
            return false;
        }

        string[] fenFields = fields[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fenFields.Length < 2)
        {
            return false;
        }

        if (!ReadBoard(fenFields[0], ref position))
        {
            return false;
        }

        if (fenFields[1] == "w")
        {
            position.WhiteToMove = true;
        }
        else
        if (fenFields[1] == "b")
        {
            position.WhiteToMove = false;
        }
        else
        {
            return false;
        }

        if (!int.TryParse(fields[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int whiteScore))
        {
            return false;
        }

        if (whiteScore < short.MinValue || whiteScore > short.MaxValue)
        {
            return false;
        }

        int whiteResult;
        switch (fields[2].Trim())
        {
            case "1.0":
                whiteResult = TrainingPosition.ResultWin;
                break;

            case "0.5":
                whiteResult = TrainingPosition.ResultDraw;
                break;

            case "0.0":
                whiteResult = TrainingPosition.ResultLoss;
                break;

            default:
                return false;
        }

        // White's view -> side to move's view
        if (position.WhiteToMove)
        {
            position.Score = (short)whiteScore;
            position.Result = (byte)whiteResult;
        }
        else
        {
            position.Score = (short)-whiteScore;
            position.Result = (byte)(TrainingPosition.ResultWin - whiteResult);
        }

        return true;
    }

    // FEN piece placement: rank 8 first, file a first in every rank
    private static bool ReadBoard(string board, ref TrainingPosition position)
    {
        int rank = Square.RankCount - 1;
        int file = 0;

        foreach (char c in board)
        {
            if (c == '/')
            {
                if (file != Square.FileCount || rank == 0)
                {
                    return false;
                }

                rank--;
                file = 0;
                continue;
            }

            if (c >= '1' && c <= '8')
            {
                file += c - '0';
                if (file > Square.FileCount)
                {
                    return false;
                }

                continue;
            }

            int piece = Piece.PieceFromFenChar(c, out int color);
            if (piece == Piece.None || file >= Square.FileCount || position.FeatureCount >= NnueConfig.MaxPieces)
            {
                return false;
            }

            int square = Square.Make(file, rank);
            position.Features[position.FeatureCount] = (ushort)NnueConfig.WhiteIndex(color, piece, square);
            position.FeatureCount++;
            file++;
        }

        return rank == 0 && file == Square.FileCount;
    }
}
