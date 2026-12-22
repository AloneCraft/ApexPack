using MemoryPack;

namespace ApexPack.BenchmarkSuite.Models;

[Packable, MemoryPackable]
public partial struct BenchFixedValue16
{
    public int A, B, C, D;
}

[Packable, MemoryPackable]
public partial struct BenchFixedValue32
{
    public BenchFixedValue16 A, B;
}

[Packable, MemoryPackable]
public partial struct BenchFixedValue64
{
    public BenchFixedValue32 A, B;
}

[Packable, MemoryPackable]
public partial struct BenchFixedValue128
{
    public BenchFixedValue16 A, B, C, D, E, F, G, H;
}

[Packable, MemoryPackable]
public partial class BenchFixedClass16
{
    public int A, B, C, D;
}

[Packable, MemoryPackable]
public partial class BenchFixedClass128
{
    public BenchFixedValue16 A, B, C, D, E, F, G, H;
}

[Packable, MemoryPackable]
public partial struct BenchTextValue
{
    public int Id;
    public string Text;
}

[Packable, MemoryPackable]
public partial class BenchTextClass
{
    public int Id;
    public string Text = "";
}

[Packable, MemoryPackable]
public partial class BenchOptionalText
{
    public int Id;
    public string? Text;
}

[Packable, MemoryPackable]
public partial class BenchRequiredChild
{
    public BenchFixedClass16 Child = null!;
}

[Packable, MemoryPackable]
public partial class BenchOptionalChild
{
    public BenchFixedClass16? Child;
}
