using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace FM27Exporter
{
    // Optional (Export.Profile): times a few game methods while an export runs, to see where the time goes.
    internal static class Profiler
    {
        private sealed class Slot
        {
            public string Label = string.Empty;
            public long Ticks;
            public int Calls;
            public int Depth;
            public long Start;
        }

        private static readonly Dictionary<MethodBase, Slot> Slots = new Dictionary<MethodBase, Slot>();
        private static readonly List<Slot> Order = new List<Slot>();
        private static bool _installed;
        private static int _gcGame, _gcPlugin;

        private static int GameCollections()
        {
            try { return Il2CppSystem.GC.CollectionCount(0); }
            catch { return -1; }
        }

        public static bool Active { get; private set; }

        // Game 27.2.0 split GameInteropSubsystem.Tick into ProcessReplies (which runs the native core tick)
        // and SendRequests (which hands the data requests to the core). Rows of one group replace each other
        // from one game version to the next, so a missing one is reported only when the whole group is missing.
        private const string Interop = "game interop";

        private static readonly (Type type, string method, string label, string? group)[] Targets =
        {
            (typeof(FM.GamePlugin.GameInteropSubsystem), "Tick", "game interop tick (all)", Interop),
            (typeof(FM.GamePlugin.GameInteropSubsystem), "ProcessReplies", "game interop: replies", Interop),
            (typeof(FM.GamePlugin.GamePlugin), "Tick", "  native core tick", null),
            (typeof(FM.GamePlugin.GameInteropSubsystem), "SendRequests", "game interop: requests", Interop),
            (typeof(FM.GamePlugin.GamePlugin), "PerformChannelActions", "  data requests to core", null),
            (typeof(SI.Bindable.StreamedTable), "OnBindItem", "table row bind", null),
            (typeof(UnityEngine.UIElements.UIElementsRuntimeUtility), "UpdatePanels", "UI update (all)", null),
            (typeof(UnityEngine.UIElements.Panel), "TickSchedulingUpdaters", "  UI scheduled callbacks", null),
            (typeof(UnityEngine.UIElements.Panel), "UpdateBindings", "  UI bindings", null),
            (typeof(UnityEngine.UIElements.Panel), "UpdateDataBinding", "  UI data binding", null),
            (typeof(UnityEngine.UIElements.Panel), "ApplyStyles", "  UI styles", null),
            (typeof(UnityEngine.UIElements.Panel), "ValidateLayout", "  UI layout", null),
            (typeof(UnityEngine.UIElements.Panel), "UpdateAnimations", "  UI animations", null),
            (typeof(UnityEngine.UIElements.Panel), "UpdateForRepaint", "  UI prepare repaint", null),
            (typeof(UnityEngine.UIElements.UIElementsRuntimeUtility), "RepaintPanels", "UI repaint (text, meshes)", null),
        };

        public static void Install()
        {
            if (_installed)
                return;
            _installed = true;
            var harmony = new Harmony(Plugin.Guid + ".profiler");
            var pre = new HarmonyMethod(typeof(Profiler).GetMethod(nameof(Pre), BindingFlags.Static | BindingFlags.NonPublic));
            var post = new HarmonyMethod(typeof(Profiler).GetMethod(nameof(Post), BindingFlags.Static | BindingFlags.NonPublic));
            var done = new List<string>();
            var found = new HashSet<string>();
            var absent = 0;
            foreach (var (type, methodName, label, group) in Targets)
            {
                var typeName = type.FullName ?? type.Name;
                try
                {
                    var method = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(m => m.Name == methodName);
                    if (method == null)
                    {
                        if (group == null)
                            Plugin.Logger.LogWarning($"Profiler: {typeName}.{methodName} not found.");
                        else
                            absent++;
                        continue;
                    }
                    if (group != null)
                        found.Add(group);
                    harmony.Patch(method, pre, post);
                    var slot = new Slot { Label = label };
                    Slots[method] = slot;
                    Order.Add(slot);
                    done.Add(methodName);
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogWarning($"Profiler: could not time {typeName}.{methodName}: {ex.Message}");
                }
            }
            foreach (var group in Targets.Select(t => t.group).Where(g => g != null).Distinct())
            {
                if (!found.Contains(group!))
                    Plugin.Logger.LogWarning($"Profiler: no {group} method found.");
            }
            Plugin.Logger.LogInfo($"Profiler ready ({done.Count} of {Targets.Length - absent} methods).");
        }

        public static void Begin()
        {
            if (!_installed || Order.Count == 0)
                return;
            foreach (var s in Order)
            {
                s.Ticks = 0;
                s.Calls = 0;
                s.Depth = 0;
            }
            _gcGame = GameCollections();
            _gcPlugin = GC.CollectionCount(0);
            Active = true;
        }

        public static string End(double totalSeconds)
        {
            Active = false;
            if (Order.Count == 0)
                return "Profiler: nothing timed.";
            var lines = Order.Select(s =>
            {
                var secs = s.Ticks / (double)Stopwatch.Frequency;
                return $"  {s.Label,-28} {secs,8:0.0}s {100 * secs / Math.Max(0.001, totalSeconds),5:0}%  {s.Calls,8} calls";
            });
            var gcGame = GameCollections();
            var gc = gcGame >= 0 && _gcGame >= 0 ? $"{gcGame - _gcGame}" : "?";
            return $"Profile of {totalSeconds:0.0}s (garbage collections: game {gc}, plugin {GC.CollectionCount(0) - _gcPlugin}):\n" +
                   string.Join("\n", lines);
        }

        private static void Pre(MethodBase __originalMethod)
        {
            if (!Active || !Slots.TryGetValue(__originalMethod, out var s))
                return;
            if (s.Depth++ == 0)
                s.Start = Stopwatch.GetTimestamp();
        }

        private static void Post(MethodBase __originalMethod)
        {
            if (!Active || !Slots.TryGetValue(__originalMethod, out var s) || s.Depth == 0)
                return;
            s.Calls++;
            if (--s.Depth == 0)
                s.Ticks += Stopwatch.GetTimestamp() - s.Start;
        }
    }
}
