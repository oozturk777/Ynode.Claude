using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ynode.Claude;

// What a stored score means
public static class Bound
{
    public const int None = 0;
    public const int Upper = 1;   // fail low:  real score <= stored score
    public const int Lower = 2;   // fail high: real score >= stored score
    public const int Exact = 3;
}

// One table slot: two 8-byte words.
// Check = key ^ Data, so an entry half-written by another thread (torn) fails the check:
// no locks are needed when several search threads share the table.
[StructLayout(LayoutKind.Sequential)]
public struct TTEntry
{
    public ulong Check;
    public ulong Data;
}

// The unpacked contents of TTEntry.Data
//   bits  0-15  move key   (Move.Key: from, to, promoted; 0 = no move)
//   bits 16-31  score      (short, mate scores relative to the node: see Searcher.ScoreToTT)
//   bits 32-39  depth
//   bits 40-47  bound      (Bound)
//   bits 48-63  free       (age, later)
public struct TTData
{
    public int MoveKey;
    public int Score;
    public int Depth;
    public int Bound;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong Pack(int moveKey, int score, int depth, int bound)
    {
        return (ulong)(ushort)moveKey
             | ((ulong)(ushort)(short)score << 16)
             | ((ulong)(byte)depth << 32)
             | ((ulong)(byte)bound << 40);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static TTData Unpack(ulong data)
    {
        return new TTData
        {
            MoveKey = (int)(data & 0xFFFF),
            Score = (short)(data >> 16),
            Depth = (int)((data >> 32) & 0xFF),
            Bound = (int)((data >> 40) & 0xFF)
        };
    }
}

// Transposition table: search results stored by position hash key.
// One table per engine, shared by all search threads (later).
// Native memory, aligned to the 64-byte cache line: up to many GB, freed at once on resize.
public sealed unsafe class TTable : IDisposable
{
    public const int DefaultMB = 16;
    public const int MinMB = 1;
    public const int MaxMB = 64 * 1024;          // 64 GB

    private const int CacheLine = 64;

    private TTEntry* entries;
    private ulong count;

    public TTable(int megabytes)
    {
        Resize(megabytes);
    }

    public int SizeMB { get; private set; }

    // Frees the old table first, so memory is never needed twice.
    // Throws OutOfMemoryException if the new size can not be allocated (the table is then empty).
    public void Resize(int megabytes)
    {
        Free();

        ulong bytes = (ulong)megabytes * (1 << 20);
        ulong newCount = bytes / (ulong)sizeof(TTEntry);

        entries = (TTEntry*)NativeMemory.AlignedAlloc((nuint)(newCount * (ulong)sizeof(TTEntry)), CacheLine);
        count = newCount;
        SizeMB = megabytes;
        Clear();
    }

    public void Clear()
    {
        if (entries != null)
        {
            NativeMemory.Clear(entries, (nuint)(count * (ulong)sizeof(TTEntry)));
        }
    }

    // Reads the entry of 'key'. Data is read once into a local, then checked:
    // a torn or foreign entry gives false.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool LookUp(ulong key, out TTData data)
    {
        TTEntry* entry = entries + Index(key);
        ulong d = entry->Data;
        ulong c = entry->Check;

        if ((c ^ d) != key)
        {
            data = default;
            return false;
        }

        data = TTData.Unpack(d);
        return true;
    }

    // Replacement: always, except that a deeper entry of the same position is kept
    // (unless the new result is exact), and a quiescence result (depth 0) never pushes out
    // a result of the main search (depth >= 1) of any position.
    // A missing move keeps the old move of the same position.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Store(ulong key, int moveKey, int score, int depth, int bound)
    {
        TTEntry* entry = entries + Index(key);
        ulong oldData = entry->Data;

        if (depth == 0 && TTData.Unpack(oldData).Depth > 0)
        {
            return;
        }

        bool samePosition = (entry->Check ^ oldData) == key;

        if (samePosition)
        {
            TTData old = TTData.Unpack(oldData);
            if (depth < old.Depth && bound != Bound.Exact)
            {
                return;
            }

            if (moveKey == 0)
            {
                moveKey = old.MoveKey;
            }
        }

        ulong data = TTData.Pack(moveKey, score, depth, bound);
        entry->Data = data;
        entry->Check = key ^ data;
    }

    // Maps the key evenly onto [0, count): the high 64 bits of key * count.
    // Works for any table size, not only powers of two.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong Index(ulong key)
    {
        return Math.BigMul(key, count, out _);
    }

    private void Free()
    {
        if (entries != null)
        {
            NativeMemory.AlignedFree(entries);
            entries = null;
            count = 0;
            SizeMB = 0;
        }
    }

    public void Dispose()
    {
        Free();
    }
}
