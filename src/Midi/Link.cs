using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace KatanaLoader
{
    /// <summary>Couldn't get through. The message is for the user.</summary>
    sealed class LinkException : Exception
    {
        public LinkException(string message) : base(message) { }
    }

    /// <summary>What every real link does the same way: joins the pieces that come in and says once that it's over.</summary>
    abstract class Link : ILink
    {
        readonly SysExJoiner joiner = new SysExJoiner();
        readonly object ending = new object();
        int over;               // 1 when the amp is gone, 2 when we closed it ourselves
        string reason;          // why it's gone
        Action<string> lost;

        protected Link(string name, bool slow)
        {
            Name = name;
            Slow = slow;
        }

        public string Name { get; private set; }
        public bool Slow { get; private set; }
        public event Action<byte[]> Received;

        /// <summary>Those who come too late hear about it as well.</summary>
        public event Action<string> Lost
        {
            add
            {
                lock (ending)
                {
                    lost += value;
                    if (reason != null) Tell(value);
                }
            }
            remove { lock (ending) lost -= value; }
        }

        public abstract void Send(byte[] message);
        public abstract void Dispose();

        public bool Over { get { return over != 0; } }

        /// <summary>For Dispose. True only the first time.</summary>
        protected bool Finish()
        {
            return Interlocked.Exchange(ref over, 2) != 2;
        }

        /// <summary>Some MIDI bytes came in. Whole messages go on, one at a time and in order.</summary>
        protected void Hear(IEnumerable<byte> bytes)
        {
            lock (joiner)
            {
                foreach (var message in joiner.Add(bytes))
                {
                    var received = Received;
                    if (received == null || Over) continue;
                    try { received(message); }
                    catch (Exception e) { Log.Write("Trouble with " + SysEx.Hex(message) + ": " + e); }
                }
            }
        }

        /// <summary>The amp is gone.</summary>
        protected void Lose(string why)
        {
            if (Interlocked.CompareExchange(ref over, 1, 0) != 0) return;
            Log.Write(Name + " is gone: " + why);
            lock (ending)
            {
                reason = why;
                if (lost != null) Tell(lost);
            }
        }

        /// <summary>From another thread, so whoever hears it can close this link at once.</summary>
        void Tell(Action<string> listener)
        {
            string why = reason;
            ThreadPool.QueueUserWorkItem(_ => listener(why));
        }

        protected static LinkException Nobody()
        {
            return new LinkException(Text.Say("The amp is gone.", "Nie ma już połączenia z piecem."));
        }

        /// <summary>Asks who is there. False when nobody answers.</summary>
        public static async Task<bool> Greet(ILink link, int times, int wait)
        {
            var answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<byte[]> listen = m =>
            {
                if (m.Length < 6 || m[1] != 0x7E || m[3] != 0x06 || m[4] != 0x02) return;
                Log.Write("  it is " + SysEx.Hex(m));
                answer.TrySetResult(SysEx.ModelFrom(m));
            };
            link.Received += listen;
            try
            {
                for (int i = 1; i <= times; i++)
                {
                    var clock = Stopwatch.StartNew();
                    link.Send(SysEx.WhoAreYou);
                    bool answered = await Task.WhenAny(answer.Task, Task.Delay(wait)).ConfigureAwait(false) == answer.Task;
                    Log.Write("  who are you, " + i + ": " + (answered ? "" : "nothing in ") + clock.ElapsedMilliseconds + " ms");
                    if (!answered) continue;
                    if (answer.Task.Result >= 0) return true;
                    throw new LinkException(Text.Say(
                        "This is an older Katana. The program only gets along with Gen 3.",
                        "To starsza Katana, a program dogaduje się tylko z Gen 3."));
                }
                return false;
            }
            finally { link.Received -= listen; }
        }
    }
}
