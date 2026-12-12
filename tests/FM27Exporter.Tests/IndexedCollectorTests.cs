using System;
using System.Collections.Generic;
using System.Linq;
using FM27Exporter.Core;
using Xunit;

namespace FM27Exporter.Tests
{
    internal sealed class FakeIndexedList : IIndexedList
    {
        private readonly int _count, _window, _fillDelay, _staleFrames, _cellStagger, _revealDelay;
        private readonly HashSet<int> _neverLoads, _selected;
        private readonly bool _ignoreReveal;
        private readonly List<Element> _elements = new List<Element>();
        private int _frame, _start, _pendingStart = -1, _pendingSince;

        private sealed class Element
        {
            public long Id;
            public int Index = -1;
            public int BoundAt;
            public string[]? Previous;
        }

        public FakeIndexedList(int count, int window = 40, int fillDelay = 3, int staleFrames = 0, int cellStagger = 0,
            int revealDelay = 0, IEnumerable<int>? neverLoads = null, IEnumerable<int>? selected = null, bool ignoreReveal = false)
        {
            _count = count;
            _window = window;
            _fillDelay = fillDelay;
            _staleFrames = staleFrames;
            _cellStagger = cellStagger;
            _revealDelay = revealDelay;
            _ignoreReveal = ignoreReveal;
            _neverLoads = new HashSet<int>(neverLoads ?? Enumerable.Empty<int>());
            _selected = new HashSet<int>(selected ?? Enumerable.Empty<int>());
            for (var i = 0; i < window; i++)
                _elements.Add(new Element { Id = 1000 + i });
            Bind();
        }

        public int Reveals { get; private set; }

        public static string Value(int row, int col) => $"r{row}c{col}";

        public void Reveal(int index)
        {
            Reveals++;
            if (_ignoreReveal)
                return;
            _pendingStart = Math.Max(0, Math.Min(index, _count - _window));
            _pendingSince = _frame;
        }

        public void Frame()
        {
            _frame++;
            if (_pendingStart >= 0 && _frame - _pendingSince > _revealDelay)
            {
                _start = _pendingStart;
                _pendingStart = -1;
                Bind();
            }
        }

        private void Bind()
        {
            var wanted = Enumerable.Range(_start, Math.Min(_window, _count)).ToHashSet();
            var free = new Queue<Element>(_elements.Where(e => !wanted.Contains(e.Index)));
            var bound = _elements.Where(e => wanted.Contains(e.Index)).Select(e => e.Index).ToHashSet();
            foreach (var i in wanted.Where(i => !bound.Contains(i)).OrderBy(i => i))
            {
                var e = free.Dequeue();
                e.Previous = e.Index >= 0 ? Cells(e.Index, int.MaxValue) : null;
                e.Index = i;
                e.BoundAt = _frame;
            }
        }

        private string[] Cells(int index, int age)
        {
            var cells = new string[4];
            cells[0] = string.Empty;
            for (var c = 1; c < 4; c++)
                cells[c] = age >= _fillDelay + (c - 1) * _cellStagger && !_neverLoads.Contains(index) ? Value(index, c - 1) : string.Empty;
            return cells;
        }

        public IReadOnlyList<IIndexedRow> ActiveRows()
        {
            var rows = new List<IIndexedRow>();
            foreach (var e in _elements.Where(e => e.Index >= 0))
            {
                var age = _frame - e.BoundAt;
                var cells = age < _staleFrames && e.Previous != null ? e.Previous : Cells(e.Index, age);
                rows.Add(new Row(e.Index, e.Id, cells, _selected.Contains(e.Index)));
            }
            return rows;
        }

        private sealed class Row : IIndexedRow
        {
            private readonly string[] _cells;

            public Row(int index, long element, string[] cells, bool selected)
            {
                Index = index;
                Element = element;
                _cells = cells;
                Selected = selected;
            }

            public int Index { get; }
            public long Element { get; }
            public int CellCount => _cells.Length;
            public string Cell(int index) => _cells[index];
            public bool Selected { get; }
        }
    }

    public class IndexedCollectorTests
    {
        private static int[] Mapping(int cells) => new[] { 1, 2, 3 };

        private static IndexedCollector Run(FakeIndexedList list, int count, ScrollCollectorOptions? options = null,
            IEnumerable<int>? targets = null, int maxFrames = 100000)
        {
            var time = 0.0;
            var collector = new IndexedCollector(list, 3, Mapping, count, options ?? new ScrollCollectorOptions(),
                clock: () => time, targets: targets);
            for (var f = 0; f < maxFrames && !collector.Finished; f++)
            {
                collector.Tick();
                list.Frame();
                time += 1.0 / 30;
            }
            Assert.True(collector.Finished, "collector did not finish");
            return collector;
        }

        private static void AssertRows(IndexedCollector collector, IEnumerable<int> indices)
        {
            var expected = indices.ToList();
            var rows = collector.Rows.Rows();
            Assert.Equal(expected.Count, rows.Count);
            for (var i = 0; i < expected.Count; i++)
                for (var c = 0; c < 3; c++)
                    Assert.Equal(FakeIndexedList.Value(expected[i], c), rows[i][c]);
        }

        [Fact]
        public void CollectsEveryRowInFewSteps()
        {
            var list = new FakeIndexedList(1000, window: 100);
            var collector = Run(list, 1000);
            Assert.Equal("all rows", collector.EndReason);
            AssertRows(collector, Enumerable.Range(0, 1000));
            Assert.InRange(collector.Steps, 10, 12);
            Assert.Equal(0, collector.UnsettledRows);
        }

        [Fact]
        public void IgnoresRecycledRowsStillShowingThePreviousItem()
        {
            var list = new FakeIndexedList(500, window: 50, fillDelay: 6, staleFrames: 5);
            var collector = Run(list, 500);
            AssertRows(collector, Enumerable.Range(0, 500));
        }

        [Fact]
        public void WaitsForCellsThatFillLate()
        {
            var list = new FakeIndexedList(300, window: 60, fillDelay: 2, cellStagger: 2);
            var collector = Run(list, 300);
            AssertRows(collector, Enumerable.Range(0, 300));
        }

        [Fact]
        public void HandlesASlowScroll()
        {
            var list = new FakeIndexedList(400, window: 40, revealDelay: 4);
            var collector = Run(list, 400);
            AssertRows(collector, Enumerable.Range(0, 400));
        }

        [Fact]
        public void ExportsOnlyTheTargets()
        {
            var targets = new[] { 3, 4, 250, 251, 999 };
            var list = new FakeIndexedList(1000, window: 40, selected: targets);
            var collector = Run(list, 1000, targets: targets);
            Assert.Equal("selected rows", collector.EndReason);
            AssertRows(collector, targets);
            Assert.True(collector.Steps <= 4, $"steps {collector.Steps}");
            Assert.Equal(targets.OrderBy(t => t), collector.SelectedIndices.OrderBy(t => t));
        }

        [Fact]
        public void SkipsARowThatNeverLoads()
        {
            var list = new FakeIndexedList(200, window: 50, neverLoads: new[] { 120 });
            var collector = Run(list, 200);
            AssertRows(collector, Enumerable.Range(0, 200).Where(i => i != 120));
            Assert.Equal(new[] { 120 }, collector.Rows.MissingIndices(200));
        }

        [Fact]
        public void StopsWhenTheListDoesNotScroll()
        {
            var list = new FakeIndexedList(500, window: 50, ignoreReveal: true);
            var collector = Run(list, 500);
            Assert.Equal("stuck", collector.EndReason);
            Assert.Equal(50, collector.Count);
        }

        [Fact]
        public void EmptyList()
        {
            var collector = Run(new FakeIndexedList(0, window: 0), 0);
            Assert.Equal("empty", collector.EndReason);
            Assert.Equal(0, collector.Count);
        }

        [Fact]
        public void StopsAtMaxRows()
        {
            var list = new FakeIndexedList(1000, window: 100);
            var collector = Run(list, 1000, new ScrollCollectorOptions { MaxRows = 250 });
            Assert.Equal("max rows", collector.EndReason);
            AssertRows(collector, Enumerable.Range(0, 250));
        }
    }
}
