// Автомощность: держит заданный FPS наименьшими ваттами. Только расчёт, без обращений к процессору.
using System;

namespace BlazeButtons.Play
{
    public class AutoPower
    {
        // Не выше 30 Вт: больше эта консоль всё равно не принимает, и так безопасно от батареи.
        public const int MinW = 8, MaxW = 30, MinTarget = 20, MaxTarget = 120;
        const long Second = 10000000, Pause = 2 * Second, Window = 2 * Second;
        public int Target, W;
        long from, floorUntil;
        int count, calm, floor, patience = 60;
        double sum;

        public AutoPower(int target, int startW) { Target = target; W = Clamp(startW); }

        static int Clamp(int w) { return Math.Max(MinW, Math.Min(MaxW, w)); }

        public void Retarget(int target) { Target = target; floorUntil = 0; patience = 60; calm = 0; }

        // Очередное измерение FPS. Возвращает новую мощность или 0, если менять нечего.
        public int Reading(double fps, long now)
        {
            // Загрузка, меню Windows или свёрнутая игра: судить не по чему.
            if (fps <= 0) { Restart(now + Pause); return 0; }
            if (from == 0) Restart(now);
            if (now < from) return 0;
            sum += fps; count++;
            if (now < from + Window) return 0;
            double avg = sum / count;
            Restart(now);

            int next = W;
            if (avg < Target * 0.97)
            {
                // Этих ватт мало. Запоминаем и какое-то время ниже не пробуем, иначе FPS будет качаться.
                patience = avg < Target * 0.9 ? 60 : Math.Min(300, patience * 2);
                floor = W + 1; floorUntil = now + patience * Second;
                next += avg < Target * 0.8 ? 6 : avg < Target * 0.9 ? 3 : 1;
                calm = 0;
            }
            else if (avg > Target * 1.5) next -= 6;
            else if (avg > Target * 1.15) next -= 3;
            else if (avg > Target * 1.05) next--;
            else if (++calm >= 3) { calm = 0; next--; }   // FPS в норме: проверяем, хватит ли на ватт меньше
            if (next < W && now < floorUntil) next = Math.Min(W, Math.Max(next, floor));
            next = Clamp(next);
            if (next == W) return 0;
            W = next;
            Restart(now + Pause);   // ждём, пока игра и счётчик почувствуют перемену
            return W;
        }

        void Restart(long at) { from = at; sum = 0; count = 0; }
    }
}
