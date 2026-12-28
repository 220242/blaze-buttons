using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Режимы консоли")]
[assembly: AssemblyDescription("Надпись при смене режима кнопкой консоли, свои названия режимов")]
[assembly: AssemblyCompany("Blaze Buttons")]
[assembly: AssemblyVersion("5.0.0.0")]
[assembly: AssemblyFileVersion("5.0.0.0")]

namespace BlazeButtons.Modes
{
    public class ModesModule : Module
    {
        public override string Id { get { return "modes"; } }

        public override void Start(IHost host)
        {
            IConsole console = host.Find<IConsole>();
            host.AddPage(Glyph.Modes, new ModesPage(console.Settings, delegate { console.Save(); console.Show(true); }, console.Save));
            console.ModeChanged += delegate { console.Show(true); };
            console.PadChanged += delegate(bool mouse) { if (console.Settings.PadNotes == true) host.Note(mouse ? "Стики: мышь" : "Стики: геймпад", mouse ? Ui.Warn : Ui.Cool); };
            console.Show(false);
        }
    }

    // «Режимы»: надпись при смене режима кнопкой консоли и названия режимов.
    class ModesPage : Page
    {
        readonly Card look = new Card(), names = new Card();
        readonly Caption showTitle = new Caption("Когда показывать", 17, true, Ui.Text, false), placeTitle = new Caption("Место на экране", 17, true, Ui.Text, false),
            namesTitle = new Caption("Названия режимов кнопки «Режим»", 17, true, Ui.Text, false),
            hint = new Caption("Знак «?» рядом с режимом означает, что программа запустилась недавно и режим мог измениться без неё. После первого нажатия кнопки он известен точно.", 14, false, Ui.Dim, true);
        readonly Choice show = new Choice();
        readonly CornerPicker corner;
        readonly Switch pad = new Switch("Переключение стиков", "сообщать «мышь» и «геймпад»");
        readonly Choice[] modes = { new Choice(), new Choice(), new Choice() };
        static readonly string[] ShowKeys = { "always", "switch", "off" }, ShowNames = { "Всегда", "Только при переключении", "Никогда" };

        public ModesPage(OverlaySettings o, Action changed, Action save) : base("Надпись режима", "Режимы")
        {
            show.Text = ShowNames[Array.IndexOf(ShowKeys, o.Show)];
            show.Click += delegate
            {
                int i = Sheet.Pick(FindForm(), "Когда показывать", ShowNames, Array.IndexOf(ShowKeys, o.Show));
                if (i < 0) return;
                o.Show = ShowKeys[i]; show.Text = ShowNames[i]; changed();
            };
            corner = new CornerPicker(o.Corner);
            corner.Changed += delegate(string v) { o.Corner = v; changed(); };
            pad.Checked = o.PadNotes == true;
            pad.Changed += delegate { o.PadNotes = pad.Checked; save(); };
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                modes[i].Text = o.Names[i];
                modes[i].Click += delegate
                {
                    string s = Sheet.Ask(FindForm(), "Название режима " + (n + 1), o.Names[n], 40);
                    if (string.IsNullOrEmpty(s)) return;
                    o.Names[n] = s; modes[n].Text = s; changed();
                };
                names.Controls.Add(modes[i]);
            }
            look.Controls.AddRange(new Control[] { showTitle, show, placeTitle, corner, pad });
            names.Controls.Add(namesTitle); names.Controls.Add(hint);
            Controls.Add(look); Controls.Add(names);
        }

        protected override void Arrange(int width, int height)
        {
            int y = Ui.Px(Top0), gap = Ui.Px(Gap), w = (width - gap) / 2, m = Ui.Px(24), i = w - 2 * m;
            Put(look, 0, y, w, Ui.Px(474)); Put(names, w + gap, y, width - w - gap, Ui.Px(474));
            Put(showTitle, m, Ui.Px(20), i, Ui.Px(26)); Put(show, m, Ui.Px(54), i, Ui.Px(52));
            Put(placeTitle, m, Ui.Px(130), i, Ui.Px(26)); Put(corner, m, Ui.Px(164), i, Ui.Px(196));
            Put(pad, m, Ui.Px(384), i, Ui.Px(64));
            Put(namesTitle, m, Ui.Px(20), i, Ui.Px(26));
            for (int n = 0; n < 3; n++) Put(modes[n], m, Ui.Px(54 + 64 * n), i, Ui.Px(52));
            Put(hint, m, Ui.Px(260), i, Ui.Px(110));
        }
    }
}
