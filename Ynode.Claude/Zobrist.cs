using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Random 64-bit keys for Zobrist hashing.
// A position's hash is the XOR of the keys of everything in it.
// Keys come from a fixed start state, so the same position always gets the same hash.
public static class Zobrist
{
    // SplitMix64 step: 2^64 / golden ratio. Part of the algorithm, do not change.
    private const ulong GoldenGamma = 0x9E3779B97F4A7C15;

    private static readonly ulong[] pieceKeys = new ulong[Color.Count * Piece.Count * Square.Count];   // [color][piece][square]
    private static readonly ulong[] castlingKeys = new ulong[Castling.Count];   // one per castling rights value 0..15
    private static readonly ulong[] enPassantKeys = new ulong[Square.FileCount];   // one per file a..h

    // XORed in when Black is to move
    public static readonly ulong SideKey;

    static Zobrist()
    {
        ulong state = 0;   // fixed start: keys are the same on every run

        for (int i = 0; i < pieceKeys.Length; i++)
        {
            pieceKeys[i] = NextRandom(ref state);
        }
        for (int i = 0; i < castlingKeys.Length; i++)
        {
            castlingKeys[i] = NextRandom(ref state);
        }
        for (int i = 0; i < enPassantKeys.Length; i++)
        {
            enPassantKeys[i] = NextRandom(ref state);
        }
        SideKey = NextRandom(ref state);

        Debug.Assert(Checksum() == ExpectedChecksum, "Zobrist keys have changed");
    }

    // Fingerprint of all keys. If the generator, the start state or the key order
    // changes, Checksum() changes too, and old hash values (TT debug sessions,
    // test positions) can no longer be reproduced.
    private const ulong ExpectedChecksum = 0xA601C558CCD57B7A;

    // Order-sensitive: swapping two keys also changes the result
    public static ulong Checksum()
    {
        ulong checksum = 0;
        foreach (ulong key in pieceKeys)
        {
            checksum = checksum * 31 + key;
        }
        foreach (ulong key in castlingKeys)
        {
            checksum = checksum * 31 + key;
        }
        foreach (ulong key in enPassantKeys)
        {
            checksum = checksum * 31 + key;
        }
        checksum = checksum * 31 + SideKey;
        return checksum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong PieceKey(int color, int piece, int square)
    {
        return pieceKeys[(color * Piece.Count + piece) * Square.Count + square];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong CastlingKey(int castlingRights)
    {
        return castlingKeys[castlingRights];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong EnPassantKey(int file)
    {
        return enPassantKeys[file];
    }

    // SplitMix64: small, fast, good-quality generator. Our own code, so the keys
    // never change between .NET versions (System.Random gives no such promise).
    private static ulong NextRandom(ref ulong state)
    {
        state += GoldenGamma;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}
