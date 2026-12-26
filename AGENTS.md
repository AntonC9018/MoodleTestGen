Read and follow `.codingrules/agent-coding-rules.md` before changing C# code,
reviewing duplication or messages, configuring builders, or writing comments.

## Encouraged practices

When there's multiple arguments to a function of the same type, or of an unclear type, 
use named arguments aggressively when the order matters.

```csharp
void f(int a, int b, int c)
{
    // assume a, b, c have semantic distinction (they're not just added together at the end)
}
f(a: 5, b: 6, c: 7);
```

Wrap things in `readonly record struct` where it makes sense.
I also suggest to use the "optional" pattern to not store them as nullable where there's a clear sentinel.

```csharp
// e.g. over this
class X
{
    public int? PositiveValueOrNull;
}

// prefer this
public readonly record struct OptionalPositiveValue(int Value)
{
    private const int NullSentinel = -1;
    public readonly bool HasValue => Value != NullSentinel;
    public static OptionalPositiveValue Null => new(NullSentinel);
}

// In PositiveValue, enforce the constraint in the constructor.
// Use Debug.Assert if it's an internal type.
```

## Suggested APIs

Use the `OneForEachEnumMember.cs` APIs if there's a collection of the same type of values.
E.g. if there are 3 distinct types of warnings and you want to have labels for them,
or the warning payload, don't create two unrelated types with 3 fields, make an enum and use `OneForEachEnumMemberArray` instead.
Also use `EnumBitArray` here, but keep in mind that it only supports up to 64 enum members.

```csharp
public enum WarningType
{
    UsedWrongName,
    InvalidFunction,
    BadApiDesign,
}

var warningLabels = OneForEach.Enum<WarningType>().Builder<string>()
    .Set(WarningType.UsedWrongName, "You have used the wrong name")
    .Set(WarningType.InvalidFunction, "Invalid function usage")
    .Set(WarningType.BadApiDesign, "API is badly designed and is too hard to use")
    .Build(); // throws on any nulls

// type of warningLabels is OneForEachEnumMemberArray<WarningType, string>

var warningsPayloads = OneForEach.Enum<WarningType>().CreateArray<WarningPayload>();
warningPayloads[WarningType.UsedWrongName] = new(...);

// type of warningsPayloads is OneForEachEnumMemberArray<WarningType, WarningPayload>


var presentWarnings = new EnumBitArray<WarningType>();
foreach (var w in warningPayload)
{
    if (w.Value.Token != default)
    {
        presentWarnings.Set(key);
    }
}

// ... use presentWarnings in some way
```


## Programming principles

ENFORCE the invariants with assertions, not with defensive programming.
We DON'T DO defensive programming in this codebase.

