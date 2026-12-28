// Язык скриптов: каждая строка задаёт скрипт и то, что он должен сделать.
using System;
using System.Collections.Generic;
using BlazeButtons.Macros;

namespace BlazeButtons
{
    static partial class Tests
    {
static string RunScript(string code,int stop=9999,int rep=1){string log="";int waits=0;var r=new ScriptRunner(1);int[] pos={0,0};
r.Key=(k,u)=>log+=(u?"-":"+")+Keys2.Name(k)+" ";r.Letter=c=>log+=c;r.Mouse=(b,u)=>log+=(u?"-":"+")+b+" ";r.Wheel=n=>log+="w"+n+" ";r.Do=t=>log+="do:"+t+" ";r.Launch=t=>log+="run:"+t+" ";r.Note=t=>log+="["+t+"] ";r.Move=(x,y)=>{pos=new[]{x,y};log+=x+","+y+" ";};r.Where=()=>pos;
r.Grab=(x,y,w,h)=>{if(x<0||y<0||x+w>1920||y+h>1080)return null;var m=new int[w*h];for(int j=0;j<h;j++)for(int i=0;i<w;i++)m[j*w+i]=(x+i==50&&y+j==60)?255:(x+i==52&&y+j==60)?0x102030:0;return m;};
r.Wait=ms=>{if(ms>1){log+=ms+" ";waits++;}else if(ms==1)waits++;return waits<stop;};
try{bool ok=r.Run(Script.Parse(code),rep);log+=ok?"OK":"STOP";}catch(ScriptException e){log+="!"+e.Message;}return log;}

        static void ScriptCheck(string code, string want, int stop = 9999, int rep = 1)
        {
            string got = RunScript(code, stop, rep);
            Check(got == want, "скрипт: " + code.Replace("\n", " | ") + "\n  вышло  " + got + "\n  нужно  " + want);
        }

        static void ScriptTests()
        {

ScriptCheck("set #a 5\nset #b #a * 2 + 1\nmsg #a #b","[5 11] OK");
ScriptCheck("set #a 10 / 3\nmsg #a","[3] OK");
ScriptCheck("for #i 4 8 2\nmsg #i\nend_for","[4] [6] [8] OK");
ScriptCheck("for #i 3 1 -1\nif #i = 2\ncontinue\nend_if\nmsg #i\nend_for\nmsg end","[3] [1] [end] OK");
ScriptCheck("for #i 1 3\nfor #j 1 3\nif #j = 2\nbreak 2\nend_if\nmsg #i#j\nend_for\nend_for","[11] OK");
ScriptCheck("repeat 2\nwait 100\nend_repeat\nrepeat 0\nmsg x\nend_repeat","100 100 OK");
ScriptCheck("while 1 = 1\nwait 5s\nend_while","5000 5000 5000 STOP",3);
ScriptCheck("while 1 = 1\nend_while","STOP",5);
ScriptCheck("if 50, 60 255\nmsg yes\nelse\nmsg no\nend_if","[yes] OK");
ScriptCheck("if_not 50, 60 255 abs\nmsg yes\nelse\nmsg no\nend_if","[no] OK");
ScriptCheck("if 52 60 0x101010 0x202040\nmsg in\nend_if","[in] OK");
ScriptCheck("if (50 60 255) and (52 60 1)\nmsg a\nelse\nmsg b\nend_if","[b] OK");
ScriptCheck("if 50 60 255 and 52 60 0x102030\nmsg a\nend_if","[a] OK");
ScriptCheck("set #two 2\nset #five 5\nif (#two < #five) or (3 > #five)\nmsg a\nend_if","[a] OK");
ScriptCheck("set #a 5\nif (#a + 1) * 2 = 12\nmsg a\nend_if","[a] OK");
ScriptCheck("if 1 xor 0\nmsg a\nend_if","[a] OK");
ScriptCheck("set #d findcolor (0, 0 100, 100 1 1 (255) %arr 2)\nif #d > 0\nleft %arr [1 1], %arr [1 2]\nelse\nmsg none\nend_if","50,60 10 +left 50 -left OK");
ScriptCheck("set #d findcolor (0 0 100 100 1 1 (R(255), R(48)+G(32)+B(10-20)) %arr 2)\nmsg #d %arr [2 1] %arr[2 3]\nset #s size(%arr)\nmsg #s","[2 52 1056816] [2] OK");
ScriptCheck("set #d findcolor (0 0 100 100 1 1 (250) %arr 2 -1 3)\nmsg #d","[1] OK");
ScriptCheck("set #c color(50 60)\nget color #e 50 60\nmsg #c #e","[255 255] OK");
ScriptCheck("goto m\nmsg no\n:m\nmsg yes","[yes] OK");
ScriptCheck("set #a 10\nset #b 13\ncall plus #a #b\nmsg $plus\nEnd_script\n\nproc plus #x #y\nset #z #x + #y\nset $result #z\nend_proc","[23] OK");
ScriptCheck("call f %a\nmsg %a [1]\nend_script\nproc f %q\nset %q [1] 7\nend_proc","[7] OK");
ScriptCheck("gosub s\nmsg b\nend_script\n:s\nmsg a\nreturn","[a] [b] OK");
ScriptCheck("send q 2000\nsend {F1}\nsend f9\nsend Ctrl+S","+Q 50 -Q 1950 +F1 50 -F1 +F9 50 -F9 +"+Keys2.Name(0xA2)+" +S 50 -S -"+Keys2.Name(0xA2)+" OK");
ScriptCheck("send_down q 3000\nsend_up q","+Q 3000 -Q OK");
ScriptCheck("send_down {Shift}\nwait 10","+"+Keys2.Name(0xA0)+" 10 -"+Keys2.Name(0xA0)+" OK");
ScriptCheck("set #a 3\nsend {F#a}","+F3 50 -F3 OK");
ScriptCheck("sendex ^v\nsendex @{F4}","+"+Keys2.Name(0xA2)+" +V 50 -V -"+Keys2.Name(0xA2)+" +"+Keys2.Name(0xA4)+" +F4 50 -F4 -"+Keys2.Name(0xA4)+" OK");
ScriptCheck("say hi","h5 i5 +Enter 50 -Enter OK");
ScriptCheck("double_left 5 6","5,6 10 +left 50 -left 50 +left 50 -left OK");
ScriptCheck("kleft_down 583, 302\nkleft_up 583, 402","583,302 10 +left 583,402 10 -left OK");
ScriptCheck("left 100 200 0 0 0 0","100,200 10 +left 50 -left OK");
ScriptCheck("exec https://a.b/c // comment\ndo monitor // x","run:https://a.b/c do:monitor OK");
ScriptCheck("set $s Привет\nif $s = привет\nmsg $s!\nend_if\nset $q sqrt(16)\nmsg $q","[Привет!] [4] OK");
ScriptCheck("set #счет 1\nset #счет #счет + 1\nmsg #счет","[2] OK");
ScriptCheck("msg a","[a] 20 [a] OK",9999,2);ScriptCheck("msg a\nend_script","[a] OK",9999,0);
ScriptCheck("if 1 = 1\nmsg","!Строка 2: после msg ничего нет.");ScriptCheck("if 1 = 1\nwait 5","!Строка 1: if не закрыт, нужен end_if.");
ScriptCheck("while 1 = 1\nend_if","!Строка 2: end_if без if: сначала закройте while из строки 1.");
ScriptCheck("foo 1","!Строка 1: не знаю команду «foo».");ScriptCheck("left 5","!Строка 1: чисел 1, а нужно 0 или 2 или 4 или 6.");
ScriptCheck("goto x","!Строка 1: нет метки «x».");ScriptCheck("set #a #b","!Строка 1: у #b ещё нет значения.");ScriptCheck("send_down {Shift}\nset #a 1 / 0","+"+Keys2.Name(0xA0)+" -"+Keys2.Name(0xA0)+" !Строка 2: деление на ноль.");
ScriptCheck("if 5000 5 1\nend_if","!Строка 1: точка 5000, 5 за краем экрана.");ScriptCheck("send_down {foo}","!Строка 1: не знаю клавишу {foo}.");ScriptCheck("break","!Строка 1: break вне цикла.");
ScriptCheck("proc a\ncall a\nend_proc\ncall a","!Строка 2: слишком много вложенных вызовов.");ScriptCheck("set %a [1] 5\nset #i 1\nset #b %a [#i] + 2\nmsg #b","[7] OK");
ScriptCheck("wait 100 + random (1)","100 OK");ScriptCheck("set #n 0\n:start\nset #n #n + 1\nif #n < 3\ngoto start\nend_if\nmsg #n","[3] OK");
// любой мусор даёт ScriptException, а не падение
var rnd=new Random(5);string[] w={"if","while","for","set","#a","$b","%c","[","]","(",")","1","-","+","=","findcolor","color","random","send","{","}","end_if","\n","\n","abs","and",",","0x","\"","left","wait","proc","call","get","break","1.5","size"};
for(int i=0;i<60000;i++){string s="";int n=rnd.Next(1,14);for(int j=0;j<n;j++)s+=w[rnd.Next(w.Length)]+(rnd.Next(4)==0?"":" ");try{RunScript(s,30);}catch(Exception e){Check(false,"сбой скрипта "+s.Replace("\n"," | ")+" "+e);break;}}

            // Примеры из описания должны читаться без ошибок.
            string[] parts = System.IO.File.ReadAllText("docs/scripts.md").Replace("\r", "").Split(new string[] { "```" }, StringSplitOptions.None);
            for (int i = 1; i < parts.Length; i += 2)
                try { Script.Parse(parts[i]); Check(true, ""); } catch (ScriptException e) { Check(false, "пример в scripts.md: " + e.Message + parts[i]); }
        }
    }
}
