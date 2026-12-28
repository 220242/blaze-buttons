// Управление меню с геймпада. Состояние читаем через XInput, как любая игра. Спрятать нажатия от игры XInput не умеет.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace BlazeButtons.Menu
{
    enum PadMove { Up, Down, Left, Right, Press, Close }

    struct PadState
    {
        public bool Here;
        public int Buttons, X, Y;   // стик от -32768 до 32767, вверх больше нуля
    }

    // Превращает состояние геймпада в отдельные нажатия. Удержание направления повторяется, A и B нет.
    class Pad
    {
        [DllImport("xinput1_4.dll")] static extern int XInputGetState(int user, byte[] state);
        internal static Func<PadState> Read = Now;   // заменяется в проверках
        const int First = 400, Next = 110, Tilt = 18000;
        static readonly int[] Masks = { 0x1, 0x2, 0x4, 0x8, 0x1000, 0x2000 };   // по порядку PadMove
        int was = -1;      // -1: меню только открыли, зажатое не считаем
        long again;

        static PadState Now()
        {
            PadState p = new PadState();
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return p;
            byte[] b = new byte[16];
            for (int i = 0; i < 4; i++)
            {
                if (XInputGetState(i, b) != 0) continue;
                p.Here = true; p.Buttons |= BitConverter.ToUInt16(b, 4);
                int x = BitConverter.ToInt16(b, 8), y = BitConverter.ToInt16(b, 10);
                if (Math.Abs(x) > Math.Abs(p.X)) p.X = x;
                if (Math.Abs(y) > Math.Abs(p.Y)) p.Y = y;
            }
            return p;
        }

        public void Reset() { was = -1; }

        public List<PadMove> Feed(PadState p, long ms)
        {
            List<PadMove> r = new List<PadMove>();
            int now = 0;
            for (int i = 0; i < Masks.Length; i++) if ((p.Buttons & Masks[i]) != 0) now |= 1 << i;
            // Стик по одной оси за раз: наклон наискосок не должен прыгать через два места.
            if (Math.Abs(p.Y) >= Math.Abs(p.X)) { if (p.Y > Tilt) now |= 1; else if (p.Y < -Tilt) now |= 2; }
            else if (p.X < -Tilt) now |= 4; else if (p.X > Tilt) now |= 8;
            if (was < 0) { was = now; again = long.MaxValue; return r; }
            int fresh = now & ~was;
            was = now;
            if ((fresh & 15) != 0) again = ms + First;
            else if ((now & 15) == 0) again = long.MaxValue;
            else if (ms >= again) { fresh |= now & 15; again = ms + Next; }
            for (int i = 0; i < Masks.Length; i++) if ((fresh & 1 << i) != 0) r.Add((PadMove)i);
            return r;
        }

        // Ближайшее место в нужную сторону; -1: там ничего нет.
        public static int Go(IList<Rectangle> all, int from, PadMove to)
        {
            bool tall = to == PadMove.Up || to == PadMove.Down;
            int sign = to == PadMove.Up || to == PadMove.Left ? -1 : 1, best = -1;
            long least = long.MaxValue;
            Rectangle a = all[from];
            for (int i = 0; i < all.Count; i++)
            {
                Rectangle b = all[i];
                int ahead = sign * (tall ? Mid(b.Top, b.Bottom) - Mid(a.Top, a.Bottom) : Mid(b.Left, b.Right) - Mid(a.Left, a.Right));
                // Соседи в другую сторону перекрываются с нами, их не считаем.
                bool clear = tall ? (sign > 0 ? b.Top >= a.Bottom : b.Bottom <= a.Top) : (sign > 0 ? b.Left >= a.Right : b.Right <= a.Left);
                if (i == from || ahead <= 0 || !clear) continue;
                int side = tall ? Apart(a.Left, a.Right, b.Left, b.Right) : Apart(a.Top, a.Bottom, b.Top, b.Bottom);
                if (!tall && side > 0) continue;   // влево и вправо только в своём ряду
                long cost = ahead * 4L + side * 3L + (tall ? Math.Abs(Mid(a.Left, a.Right) - Mid(b.Left, b.Right)) / 4 : 0);
                if (cost < least) { least = cost; best = i; }
            }
            return best;
        }

        static int Mid(int a, int b) { return (a + b) / 2; }
        static int Apart(int a0, int a1, int b0, int b1) { return Math.Max(0, Math.Max(b0 - a1, a0 - b1)); }
    }
}
