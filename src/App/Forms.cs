// Общие окна: экранная клавиатура, плитка и окно во весь экран.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Windows.Forms;

namespace BlazeButtons
{
    // Клавиатура на экране: касание добавляет клавишу в сочетание, повторное убирает.
    public class KeyBoard : Widget
    {
        static readonly string[] Rows = {
            "Esc F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12 PrintScreen Delete",
            "` 1 2 3 4 5 6 7 8 9 0 - = Backspace*2",
            "Tab*1.5 Q W E R T Y U I O P [ ] \\*1.5",
            "CapsLock*1.8 A S D F G H J K L ; ' Enter*2.2",
            "Shift*2.3 Z X C V B N M , . / Up Shift*1.7",
            "Ctrl*1.5 Win*1.3 Alt*1.3 Space*6.6 Apps*1.3 Left Down Right",
            "Insert Home End PageUp PageDown VolumeDown VolumeUp VolumeMute MediaPrev MediaPlay MediaNext Pause" };
        static readonly Dictionary<string, string> Labels = new Dictionary<string, string> {
            { "PrintScreen", "PrtSc" }, { "Delete", "Del" }, { "Backspace", "← Стереть" }, { "CapsLock", "Caps" }, { "Space", "Пробел" }, { "Apps", "Меню" },
            { "Left", "←" }, { "Down", "↓" }, { "Right", "→" }, { "Up", "↑" }, { "Insert", "Ins" }, { "PageUp", "PgUp" }, { "PageDown", "PgDn" },
            { "VolumeDown", "Тише" }, { "VolumeUp", "Громче" }, { "VolumeMute", "Без звука" }, { "MediaPrev", "Пред." }, { "MediaPlay", "Пауза ►" }, { "MediaNext", "След." }, { "Pause", "Pause" } };
        static readonly string[] Mods = { "Win", "Ctrl", "Alt", "Shift" };
        public const int Most = 5;
        readonly List<string> picked = new List<string>();
        public event Action Changed = delegate { };

        public string Value
        {
            get { return string.Join("+", picked.ToArray()); }
            set { picked.Clear(); if (!string.IsNullOrEmpty(value)) foreach (string s in value.Split('+')) picked.Add(s.Trim()); Order(); Invalidate(); Changed(); }
        }

        void Order()
        {
            List<string> r = new List<string>();
            foreach (string m in Mods) if (picked.Contains(m)) r.Add(m);
            foreach (string p in picked) if (Array.IndexOf(Mods, p) < 0) r.Add(p);
            picked.Clear(); picked.AddRange(r);
        }

        void Each(Func<string, Rectangle, bool> f)
        {
            float gap = Ui.Px(6), h = (Height - gap * (Rows.Length - 1)) / Rows.Length;
            for (int y = 0; y < Rows.Length; y++)
            {
                string[] keys = Rows[y].Split(' ');
                float sum = 0, x = 0;
                float[] w = new float[keys.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    int star = keys[i].IndexOf('*');
                    w[i] = star < 0 ? 1 : float.Parse(keys[i].Substring(star + 1), System.Globalization.CultureInfo.InvariantCulture);
                    if (star >= 0) keys[i] = keys[i].Substring(0, star);
                    sum += w[i];
                }
                float one = (Width - gap * (keys.Length - 1)) / sum;
                for (int i = 0; i < keys.Length; i++)
                {
                    if (f(keys[i], Rectangle.Round(new RectangleF(x, y * (h + gap), one * w[i], h)))) return;
                    x += one * w[i] + gap;
                }
            }
        }

        public void Tap(string key)
        {
            if (!picked.Remove(key)) { if (picked.Count >= Most) return; picked.Add(key); }
            Order(); Invalidate(); Changed();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            string hit = null;
            Each(delegate(string k, Rectangle r) { if (r.Contains(e.Location)) hit = k; return hit != null; });
            if (hit != null) Tap(hit);
        }

        protected override void Draw(Graphics g)
        {
            Each(delegate(string k, Rectangle r)
            {
                bool on = picked.Contains(k);
                string label;
                Ui.Fill(g, r, 9, on ? Ui.Accent : Array.IndexOf(Mods, k) >= 0 ? Ui.Pressed : Ui.Raised, Color.Empty);
                Ui.Draw(g, Labels.TryGetValue(k, out label) ? label : k, Ui.Font(k.Length == 1 ? 18 : 14, true), r, on ? Color.White : Ui.Text, Ui.Center);
                return false;
            });
        }

        // null, если отменили.
        public static string Ask(IWin32Window owner, string title, string value)
        {
            int w = Ui.Px(1080), h = Ui.Px(560), m = Ui.Px(24), b = Ui.Px(48);
            using (Sheet f = new Sheet(title, w, h))
            {
                KeyBoard k = new KeyBoard();
                Caption now = new Caption("", 20, true, Ui.Accent, false);
                Btn ok = new Btn("Готово", Look.Primary, delegate { f.DialogResult = DialogResult.OK; }), no = new Btn("Отмена", Look.Quiet, delegate { f.DialogResult = DialogResult.Cancel; }),
                    clear = new Btn("Очистить", Look.Quiet, delegate { k.Value = ""; });
                k.Changed += delegate { now.Text = k.Value.Length == 0 ? "Коснитесь одной или нескольких клавиш" : k.Value.Replace("+", " + "); ok.Enabled = k.Value.Length > 0; };
                k.Value = value;
                k.SetBounds(m, Ui.Px(66), w - 2 * m, h - Ui.Px(66) - b - 2 * m);
                int y = h - m - b;
                now.SetBounds(m, y, w - 2 * m - Ui.Px(460), b);
                clear.SetBounds(w - m - Ui.Px(444), y, Ui.Px(140), b);
                no.SetBounds(w - m - Ui.Px(292), y, Ui.Px(140), b);
                ok.SetBounds(w - m - Ui.Px(140), y, Ui.Px(140), b);
                f.Body.Controls.AddRange(new Control[] { k, now, clear, no, ok });
                return f.ShowDialog(owner) == DialogResult.OK ? k.Value : null;
            }
        }
    }

    // Большая плитка действия.
    public class Tile : Widget
    {
        public bool On;
        public string Sub = "";
        public Tile(string title, string sub, bool on, Action click) { Text = title; Sub = sub; On = on; Click += delegate { click(); }; }

        protected override void Draw(Graphics g)
        {
            Ui.Fill(g, ClientRectangle, 14, On ? Ui.Accent : Down ? Ui.Pressed : Ui.Raised, Color.Empty);
            int m = Ui.Px(18), mid = Height / 2;
            Rectangle r = new Rectangle(m, 0, Width - 2 * m, Height);
            if (Sub.Length > 0)
            {
                r = new Rectangle(m, mid - Ui.Px(25), r.Width, Ui.Px(26));
                Ui.Draw(g, Sub, Ui.Font(13, false), new Rectangle(m, mid + Ui.Px(3), r.Width, Ui.Px(20)), On ? Color.White : Ui.Dim, Ui.Left);
            }
            Ui.Draw(g, Text, Ui.Font(16, true), r, On ? Color.White : Ui.Text, Ui.Left);
        }
    }

    // Окно во весь экран поверх главного.
    public abstract class FullForm : Form
    {
        protected readonly Caption Head = new Caption("", 26, true, Ui.Text, false), Status = new Caption("", 15, false, Ui.Dim, true);
        protected const int Side = 32;

        protected FullForm()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; AutoScaleMode = AutoScaleMode.None; KeyPreview = true;
            BackColor = Ui.Back; StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            Controls.Add(Head); Controls.Add(Status);
        }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Escape) Close(); }

        public void Tell(string s, Color c) { Status.Color = c; Status.Text = s; Status.Invalidate(); }

        // Нажатия должны попасть не в это окно, поэтому на время проверки программа сворачивается.
        protected void TryOut(int wait, Action work, Action after)
        {
            Form main = Owner;
            FormWindowState was = main.WindowState;
            Hide();
            main.WindowState = FormWindowState.Minimized;
            Thread t = new Thread(delegate()
            {
                Thread.Sleep(wait);
                string error = null;
                try { work(); }
                catch (Exception e) { error = e.Message; Log.Write("ОШИБКА", "Проверка: " + e.Message); }
                try
                {
                    main.BeginInvoke((MethodInvoker)delegate
                    {
                        main.WindowState = was;
                        if (IsDisposed) return;
                        Show(); Activate();
                        after();
                        if (error != null) Tell("Не получилось: " + error, Ui.Warn);
                    });
                }
                catch (InvalidOperationException) { }   // программу закрыли
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        // Программа, ярлык или ссылка. null, если передумали.
        protected string PickTarget(string title, string value)
        {
            List<string> names = new List<string>(), values = new List<string>();
            foreach (ActionItem p in ActionBook.Open) { names.Add(p.Title); values.Add(p.Value); }
            names.Add("Своя программа…"); names.Add("Ссылка…");
            int i = Sheet.Pick(this, title, names, values.IndexOf(value));
            if (i < 0) return null;
            return i < values.Count ? values[i] : i == values.Count ? AskFile() : AskLink(value);
        }

        protected string AskFile()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = Ui.T("Программы и ярлыки|*.exe;*.lnk;*.url|Все файлы|*.*");
                return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
            }
        }

        protected string AskLink(string value)
        {
            string s = Sheet.Ask(this, "Ссылка, например https://youtube.com", value != null && value.Contains("://") ? value : "", 300);
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }
}
