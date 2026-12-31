using System;
using System.Text;

namespace KatanaLoader
{
    /// <summary>No amp needed: a pretend one answers instead.</summary>
    static partial class Tests
    {
        static int passed, failed;

        [STAThread]
        static int Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            Text.Polish = false;
            Run("files", Files);
            Run("links", Links);
            Run("amp", AmpSession);
            Run("desk", DeskWork);
            Run("listen", Listening);
            Run("mcp", AiAddsPresets);
            Console.WriteLine(failed == 0 ? "All {0} checks passed." : "{0} passed, {1} FAILED.", passed, failed);
            return failed == 0 ? 0 : 1;
        }

        static void Run(string name, Action tests)
        {
            try { tests(); }
            catch (Exception e) { failed++; Console.WriteLine("FAILED {0}: {1}", name, e); }
        }

        static void Check(bool ok, string what)
        {
            if (ok) passed++;
            else { failed++; Console.WriteLine("FAILED: " + what); }
        }

        static void Same<T>(T got, T expected, string what)
        {
            Check(Equals(got, expected), string.Format("{0}: got {1}, expected {2}", what, got, expected));
        }

        static void Throws(Action action, string part)
        {
            try { action(); }
            catch (Exception e) { Check(e.Message.Contains(part), string.Format("the message \"{0}\" should mention \"{1}\"", e.Message, part)); return; }
            Check(false, "nothing was thrown, expected: " + part);
        }
    }
}
