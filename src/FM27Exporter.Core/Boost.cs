using System;

namespace FM27Exporter.Core
{
    public sealed class Boost
    {
        public const double SlowFrameMs = 300;
        public const double HangFrameMs = 1500;

        private readonly float _start;
        private float _target;
        private bool _slow;

        public Boost(float start, float target)
        {
            _start = Math.Max(0f, start);
            _target = Math.Max(_start, target);
            Percent = _start;
        }

        public float Percent { get; private set; }
        public bool Disabled { get; private set; }
        public bool Active => !Disabled && Percent > _start;

        public string? Frame(double ms)
        {
            if (Disabled || !(Percent > _start))
                return null;
            if (ms >= HangFrameMs)
            {
                Disabled = true;
                Percent = _start;
                return $"A frame took {ms:0} ms; extra rows switched off for this export.";
            }
            if (ms >= SlowFrameMs && !_slow)
            {
                _slow = true;
                _target = Math.Max(_start, Percent / 2f);
                Percent = _target;
                return $"A frame took {ms:0} ms; extra rows reduced to {Percent:0.##}.";
            }
            return null;
        }

        public void BeforeStep()
        {
            if (!Disabled && !_slow && Percent < _target)
                Percent = Math.Min(_target, Math.Max(Percent * 1.5f, Percent + 0.5f));
            _slow = false;
        }
    }
}
