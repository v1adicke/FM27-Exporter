using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FM27Exporter.Core
{
    public interface IIndexedList
    {
        IReadOnlyList<IIndexedRow> ActiveRows();
        void Reveal(int index);
    }

    public interface IIndexedRow
    {
        int Index { get; }
        long Element { get; }
        int CellCount { get; }
        string Cell(int index);
        bool Selected { get; }
    }

    public sealed class IndexedCollector : IRowSource
    {
        private sealed class Pending
        {
            public string Key = string.Empty;
            public string[] Cells = Array.Empty<string>();
            public long Element;
            public int Since;
        }

        private const int RevealRetryFrames = 10;
        private const int FirstReadAge = 2;

        private readonly IIndexedList _list;
        private readonly int _columns;
        private readonly Func<int, int[]> _cellMapping;
        private readonly ScrollCollectorOptions _options;
        private readonly Action<string>? _log;
        private readonly Func<double> _clock;
        private readonly RowCollector _rows;
        private readonly int _limit;
        private readonly int[]? _targets;
        private readonly HashSet<int>? _targetSet;
        private readonly HashSet<int> _selected = new HashSet<int>();
        private readonly HashSet<int> _givenUp = new HashSet<int>();
        private readonly Dictionary<int, Pending> _pending = new Dictionary<int, Pending>();
        private readonly Dictionary<int, (long element, int since)> _seen = new Dictionary<int, (long, int)>();
        private readonly Dictionary<long, (int index, string key)> _lastBinding = new Dictionary<long, (int, string)>();
        private readonly Dictionary<string, int> _waits = new Dictionary<string, int>();

        private int[]? _cellOf;
        private int _cursor;
        private int _revealed = -1;
        private int _stepFrames;
        private double _stepStart;
        private int _acceptedThisStep;
        private int _idleSteps;
        private bool _started;

        public IndexedCollector(IIndexedList list, int columns, Func<int, int[]> cellMapping, int itemCount,
            ScrollCollectorOptions? options = null, Action<string>? log = null, Func<double>? clock = null,
            IEnumerable<int>? targets = null)
        {
            _list = list ?? throw new ArgumentNullException(nameof(list));
            _columns = columns;
            _cellMapping = cellMapping ?? throw new ArgumentNullException(nameof(cellMapping));
            _options = options ?? new ScrollCollectorOptions();
            _log = log;
            if (clock == null)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                clock = () => sw.Elapsed.TotalSeconds;
            }
            _clock = clock;
            _rows = new RowCollector(columns);
            Expected = Math.Max(0, itemCount);
            _limit = Math.Min(Expected, _options.MaxRows);
            if (targets != null)
            {
                _targets = targets.Where(t => t >= 0 && t < Expected).Distinct().OrderBy(t => t).ToArray();
                _targetSet = new HashSet<int>(_targets);
            }
        }

        public int Expected { get; }
        public bool Finished { get; private set; }
        public int Steps { get; private set; }
        public int Frames { get; private set; }
        public int Count => _rows.Count;
        public RowCollector Rows => _rows;
        public IReadOnlyCollection<int> SelectedIndices => _selected;
        public IReadOnlyCollection<int>? Targets => _targets;
        public int UnsettledRows { get; private set; }
        public int Reads { get; private set; }
        public int Confirms { get; private set; }
        public int Unsettled => UnsettledRows;
        public string EndReason { get; private set; } = string.Empty;

        public void Tick()
        {
            if (Finished)
                return;
            Frames++;
            if (!_started)
            {
                _started = true;
                if (_limit == 0 || (_targets != null && _targets.Length == 0)) { End(Expected == 0 ? "empty" : "max rows"); return; }
                Advance();
                return;
            }
            _stepFrames++;

            var waiting = 0;
            var cursorActive = false;
            foreach (var row in _list.ActiveRows())
            {
                var index = row.Index;
                if (index == _cursor)
                    cursorActive = true;
                if (index < 0 || index >= _limit || _rows.Has(index) || _givenUp.Contains(index))
                    continue;
                if (_targetSet != null && !_targetSet.Contains(index))
                    continue;
                if (!_seen.TryGetValue(index, out var seen) || seen.element != row.Element)
                    _seen[index] = seen = (row.Element, Frames);
                if (Frames - seen.since < FirstReadAge)
                {
                    waiting++;
                    continue;
                }
                if (_pending.TryGetValue(index, out var p) && p.Element == row.Element && Frames - p.Since < Gap)
                {
                    waiting++;
                    continue;
                }
                if (p != null && p.Element == row.Element && p.Key.Length != p.Cells.Length && Confirm(row, p))
                {
                    Accept(index, p.Cells, p.Key, row);
                    continue;
                }
                var cells = Read(row, out var key);
                string? why = null;
                if (key.Length == cells.Length)
                    why = "blank rows";
                else if (_lastBinding.TryGetValue(row.Element, out var last) && last.index != index && last.key == key)
                    why = "previous row still shown";
                else if (p == null || p.Element != row.Element || p.Key != key)
                    why = "changing";
                if (why == null)
                {
                    Accept(index, cells, key, row);
                    continue;
                }
                waiting++;
                Wait(why);
                if (why == "previous row still shown")
                    _pending.Remove(index);
                else if (p == null || p.Element != row.Element || p.Key != key)
                    _pending[index] = new Pending { Key = key, Cells = cells, Element = row.Element, Since = Frames };
            }

            if (waiting > 0 || !Done(_cursor))
            {
                if (!cursorActive && !Done(_cursor) && _stepFrames == RevealRetryFrames)
                {
                    Wait("row not shown");
                    _list.Reveal(_cursor);
                }
                if (!TimedOut())
                    return;
                GiveUp();
            }
            Advance();
        }

        private void Advance()
        {
            while (_cursor < _limit && (!Wanted(_cursor) || Done(_cursor)))
                _cursor = NextWanted(_cursor + 1);
            if (_targets != null && _targets.All(Done)) { End("selected rows"); return; }
            if (_cursor >= _limit)
            {
                End(_limit < Expected && _targets == null ? "max rows" : "all rows");
                return;
            }
            if (_revealed >= 0)
            {
                _idleSteps = _acceptedThisStep == 0 ? _idleSteps + 1 : 0;
                if (_idleSteps >= 3) { End("stuck"); return; }
            }
            Steps++;
            if (Steps > _options.MaxSteps) { End("max steps"); return; }
            _list.Reveal(_cursor);
            _revealed = _cursor;
            _stepFrames = 0;
            _stepStart = _clock();
            _acceptedThisStep = 0;
        }

        private int Gap => Math.Max(1, _options.StableFrames - 1);

        private bool TimedOut() => _stepFrames >= _options.MaxSettleFrames && _clock() - _stepStart >= _options.MaxSettleSeconds;

        private void GiveUp()
        {
            foreach (var kv in _pending.ToList())
            {
                if (Done(kv.Key))
                    continue;
                if (kv.Value.Key.Length != kv.Value.Cells.Length)
                {
                    _rows.Add(kv.Key, kv.Value.Cells);
                    UnsettledRows++;
                    _acceptedThisStep++;
                }
                else
                    _givenUp.Add(kv.Key);
            }
            _pending.Clear();
            _seen.Clear();
            if (!Done(_cursor))
            {
                _givenUp.Add(_cursor);
                _log?.Invoke($"Row {_cursor} did not appear after a scroll step; moving on.");
            }
        }

        private void Accept(int index, string[] cells, string key, IIndexedRow row)
        {
            _rows.Add(index, cells);
            _pending.Remove(index);
            _seen.Remove(index);
            _lastBinding[row.Element] = (index, key);
            if (row.Selected)
                _selected.Add(index);
            _acceptedThisStep++;
        }

        private string[] Read(IIndexedRow row, out string key)
        {
            Reads++;
            _cellOf ??= _cellMapping(row.CellCount);
            var cells = new string[_columns];
            var sb = new StringBuilder();
            for (var c = 0; c < _columns; c++)
            {
                var i = c < _cellOf.Length ? _cellOf[c] : -1;
                cells[c] = i >= 0 && i < row.CellCount ? row.Cell(i) ?? string.Empty : string.Empty;
                sb.Append(cells[c]).Append('\u001f');
            }
            key = sb.ToString();
            return cells;
        }

        private bool Confirm(IIndexedRow row, Pending p)
        {
            Confirms++;
            int first = -1, last = -1;
            for (var c = 0; c < _columns; c++)
            {
                if (p.Cells[c].Length == 0)
                {
                    if (!Same(row, p, c))
                        return false;
                    continue;
                }
                if (first < 0)
                    first = c;
                last = c;
            }
            return first < 0 || Same(row, p, first) && Same(row, p, last) && Same(row, p, (first + last) / 2);
        }

        private bool Same(IIndexedRow row, Pending p, int c)
        {
            var i = _cellOf != null && c < _cellOf.Length ? _cellOf[c] : -1;
            var value = i >= 0 && i < row.CellCount ? row.Cell(i) ?? string.Empty : string.Empty;
            return value == p.Cells[c];
        }

        private bool Done(int index) => _rows.Has(index) || _givenUp.Contains(index);

        private bool Wanted(int index) => _targetSet == null || _targetSet.Contains(index);

        private int NextWanted(int from)
        {
            if (_targets == null)
                return from;
            var i = Array.BinarySearch(_targets, from);
            if (i < 0)
                i = ~i;
            return i < _targets.Length ? _targets[i] : _limit;
        }

        private void Wait(string why) => _waits[why] = _waits.TryGetValue(why, out var n) ? n + 1 : 1;

        private void End(string reason)
        {
            EndReason = reason;
            Finished = true;
            _log?.Invoke($"Indexed collection ended ({reason}) after {Steps} steps / {Frames} frames: {_rows.Count} rows" +
                         (UnsettledRows > 0 ? $", {UnsettledRows} read before they settled" : string.Empty) +
                         (_givenUp.Count > 0 ? $", {_givenUp.Count} not readable" : string.Empty) +
                         $", {Reads} full reads ({Reads / (double)Math.Max(1, _rows.Count):0.0} per row), {Confirms} quick checks." +
                         (_waits.Count > 0 ? " Row waits: " + string.Join(", ", _waits.Select(kv => $"{kv.Key} {kv.Value}")) + "." : string.Empty));
        }
    }
}
