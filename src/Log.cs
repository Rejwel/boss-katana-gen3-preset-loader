using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace KatanaLoader
{
    /// <summary>log.txt: what went on between the program and the amp, for the day something doesn't work.</summary>
    static class Log
    {
        const int Keep = 2000;                                          // lines

        static readonly object gate = new object();
        static readonly Queue<string> early = new Queue<string>();      // said before anybody told us where to write
        static string file;
        static int lines;

        /// <summary>Every line as it comes. The probe shows them on the screen.</summary>
        public static event Action<string> Written;

        /// <summary>Where to write. Lines from before this was set go in first.</summary>
        public static string File
        {
            get { return file; }
            set
            {
                lock (gate)
                {
                    file = value;
                    try
                    {
                        lines = System.IO.File.Exists(file) ? System.IO.File.ReadLines(file).Count() : 0;
                        Append(string.Concat(early.Select(l => l + Environment.NewLine)), early.Count);
                        early.Clear();
                    }
                    catch (Exception) { }       // a program without a log still works
                }
            }
        }

        public static void Write(string line)
        {
            line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff  ", CultureInfo.InvariantCulture) + line;
            lock (gate)
            {
                try
                {
                    if (file != null) Append(line + Environment.NewLine, 1);
                    else
                    {
                        early.Enqueue(line);
                        if (early.Count > Keep) early.Dequeue();
                    }
                }
                catch (Exception) { }
            }
            var written = Written;
            if (written != null) written(line);
        }

        static void Append(string text, int count)
        {
            System.IO.File.AppendAllText(file, text);
            lines += count;
            if (lines <= Keep * 3 / 2) return;
            var last = System.IO.File.ReadAllLines(file);
            System.IO.File.WriteAllLines(file, last.Skip(last.Length - Keep));
            lines = Keep;
        }
    }
}
