namespace Ynode.Claude;

// Hash keys of the positions on the way to the current node:
// first the game (from the "position ... moves" command, the root last), then the search path.
//
//   keys: [ game 0 | game 1 | ... | root | ply 1 | ply 2 | ... | current node ]
//
// One instance per Searcher (per search thread): the array is created once and refilled on every "go".
public sealed class RepetitionHistory
{
    private const int MaxGamePly = 1024;   // game keys kept before the root; older ones can never repeat anyway

    private readonly ulong[] keys = new ulong[MaxGamePly + Searcher.MaxPly];
    private int rootIndex;                 // index of the root position in 'keys'

    // Called before the search. 'gameKeys' ends with the root position.
    public void SetGame(IReadOnlyList<ulong> gameKeys)
    {
        int count = Math.Min(gameKeys.Count, MaxGamePly);
        int first = gameKeys.Count - count;   // a very long game: keep only the last MaxGamePly keys

        for (int i = 0; i < count; i++)
        {
            keys[i] = gameKeys[first + i];
        }
        rootIndex = Math.Max(count - 1, 0);
    }

    // Called by Search at each node: the key of the position at 'ply'
    public void Set(int ply, ulong key)
    {
        keys[rootIndex + ply] = key;
    }

    // True if the position at 'ply' appeared before on the way to it.
    // - only every 2nd entry back can match: the side to move must be the same
    // - the earliest match is 4 plies back (e.g. Nf3 Nf6 Ng1 Ng8)
    // - a capture or pawn move (FiftyMoveCnt = 0) can not be undone: nothing before it can repeat
    // - a null move (when added) must also set FiftyMoveCnt = 0: a "pass" is not a legal move,
    //   so a match across it would be a false draw
    public bool IsRepetition(int ply, int fiftyMoveCnt)
    {
        int index = rootIndex + ply;
        ulong key = keys[index];
        int stop = Math.Max(index - fiftyMoveCnt, 0);

        for (int i = index - 4; i >= stop; i -= 2)
        {
            if (keys[i] == key)
            {
                return true;
            }
        }
        return false;
    }
}
