using System.Collections.Generic;
using ApexPack.BenchmarkSuite.Models;
using MemoryPack;
using MemoryPack.Formatters;

namespace ApexPack.BenchmarkSuite.Execution;

/// <summary>
/// Explicitly registers generic collection formatters used by benchmark scenarios so
/// MemoryPack does not rely on runtime MakeGenericType/Activator.CreateInstance in trimmed BrowserWasm builds.
/// </summary>
internal static class MemoryPackFormatterRegistration
{
    private static bool s_registered;

    internal static void EnsureRegistered()
    {
        if (s_registered)
        {
            return;
        }

        s_registered = true;

        RegisterIfMissing<List<int>>(static () => new ListFormatter<int>());
        RegisterIfMissing<List<BenchFixedClass16?>>(static () => new ListFormatter<BenchFixedClass16?>());
        RegisterIfMissing<LinkedList<int>>(static () => new LinkedListFormatter<int>());
        RegisterIfMissing<LinkedList<BenchFixedClass16?>>(static () => new LinkedListFormatter<BenchFixedClass16?>());

        RegisterIfMissing<Dictionary<int, int>>(static () => new DictionaryFormatter<int, int>());
        RegisterIfMissing<Dictionary<int, BenchFixedClass16?>>(static () => new DictionaryFormatter<int, BenchFixedClass16?>());
        RegisterIfMissing<SortedDictionary<int, int>>(static () => new SortedDictionaryFormatter<int, int>());
        RegisterIfMissing<SortedDictionary<int, BenchFixedClass16?>>(static () => new SortedDictionaryFormatter<int, BenchFixedClass16?>());
        RegisterIfMissing<SortedList<int, int>>(static () => new SortedListFormatter<int, int>());
        RegisterIfMissing<SortedList<int, BenchFixedClass16?>>(static () => new SortedListFormatter<int, BenchFixedClass16?>());
    }

    private static void RegisterIfMissing<T>(Func<MemoryPackFormatter<T>> factory)
    {
        if (!MemoryPackFormatterProvider.IsRegistered<T>())
        {
            MemoryPackFormatterProvider.Register(factory());
        }
    }
}
