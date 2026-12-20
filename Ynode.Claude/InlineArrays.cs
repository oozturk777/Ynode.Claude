using System.Runtime.CompilerServices;

namespace Ynode.Claude;

// Fixed-size arrays stored inline: the elements live inside the owning struct,
// with no separate heap array. Index them like normal arrays: a[i].
// They convert to Span<T> for Fill / Clear.

[InlineArray(2)]
public struct InlineArray2<T>
{
    private T element;
}

[InlineArray(6)]
public struct InlineArray6<T>
{
    private T element;
}

[InlineArray(64)]
public struct InlineArray64<T>
{
    private T element;
}

[InlineArray(128)]
public struct InlineArray128<T>
{
    private T element;
}

[InlineArray(256)]
public struct InlineArray256<T>
{
    private T element;
}

// Compile-time size checks: a constant difference stored in a uint must not be negative,
// so the build fails unless both differences are 0, i.e. the two sizes are equal.
internal static class SizeCheck
{
    public const uint PvPathFitsMaxPly1 = PvPath.Capacity - Searcher.MaxPly;
    public const uint PvPathFitsMaxPly2 = Searcher.MaxPly - PvPath.Capacity;
}
