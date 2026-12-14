namespace DataProfiler.Core.Import;

/// <summary>
/// Keeps a fixed-size random sample of a stream of rows (reservoir sampling), so a file
/// of any length is read once with bounded memory. Rows come back in file order.
/// </summary>
internal sealed class RowSampler
{
    private readonly int _capacity;
    private readonly Random _random;
    private readonly List<(long Index, object?[] Row)> _rows = new();

    public RowSampler(int capacity, int seed)
    {
        _capacity = Math.Max(1, capacity);
        _random = new Random(seed);
    }

    public long Seen { get; private set; }

    public void Add(object?[] row)
    {
        var index = Seen++;
        if (_rows.Count < _capacity)
        {
            _rows.Add((index, row));
            return;
        }
        var j = (long)(_random.NextDouble() * (index + 1));
        if (j < _capacity) _rows[(int)j] = (index, row);
    }

    public List<object?[]> Result() => _rows.OrderBy(r => r.Index).Select(r => r.Row).ToList();
}
