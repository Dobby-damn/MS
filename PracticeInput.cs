using System;

namespace InterviewCorgi
{
    // null follows the saved preference; true/false override only this capture group.
    public sealed class PracticeGesture
    {
        public event Action<bool?> Triggered;
        bool down, moved;
        int clicks, x, y;
        long pressedAt, groupAt, blockedUntil = -1;

        public void Reset() { down = false; moved = false; clicks = 0; blockedUntil = -1; }
        public void Down(long now, int px, int py)
        {
            if (now <= blockedUntil) { down = false; return; }
            Tick(now);
            if (clicks > 0 && now - groupAt > 1000) clicks = 0;
            if (clicks == 0) groupAt = now;
            down = true; moved = false; pressedAt = now; x = px; y = py;
        }
        public void Move(int px, int py)
        {
            if (down && (Math.Abs(px - x) > 8 || Math.Abs(py - y) > 8)) moved = true;
        }
        public void Up(long now)
        {
            if (!down) return;
            down = false;
            if (moved) { clicks = 0; return; }
            long held = now - pressedAt;
            if (held >= 2000) { Fire(held >= 5000); return; }
            if (held >= 500) { clicks = 0; return; }
            if (now - groupAt > 1000) { clicks = 0; return; }
            clicks++;
            if (clicks == 4) Fire(true);
        }
        public void Tick(long now)
        {
            // Defer the third click until the 1-second group closes, so a fourth
            // click can select thinking without submitting a duplicate request.
            if (!down && clicks > 0 && now - groupAt > 1000)
            {
                if (clicks == 3) Fire(null); else clicks = 0;
            }
        }
        void Fire(bool? thinking)
        {
            blockedUntil = groupAt + 1000;
            clicks = 0;
            var handler = Triggered; if (handler != null) handler(thinking);
        }
    }

    public sealed class PracticeKeyGesture
    {
        public event Action<bool?> Triggered;
        bool pressed;
        long started;
        public void Down(long now) { if (!pressed) { pressed = true; started = now; } }
        public void Up(long now)
        {
            if (!pressed) return;
            pressed = false;
            var handler = Triggered; if (handler != null) handler(now - started >= 1000 ? (bool?)true : null);
        }
        public void Reset() { pressed = false; }
    }

    public sealed class PracticeCancelGate
    {
        bool warned;
        public void Reset() { warned = false; }
        public bool RequestStop() { if (warned) return true; warned = true; return false; }
    }
}
