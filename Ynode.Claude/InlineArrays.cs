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
