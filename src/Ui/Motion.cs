using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace KatanaLoader
{
    /// <summary>
    /// Everything that moves on the screen. Each owner has one move at a time, a new one takes over
    /// from wherever the old one got to.
    /// </summary>
    static class Motion
    {
        sealed class Move
        {
            public object Owner;
            public double Start, Length;
            public Action<double> Step;
            public Action Done;
        }

        static readonly List<Move> moves = new List<Move>();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static double? byHand;      // recordings move time themselves, frame by frame

        static double Now { get { return byHand ?? clock.Elapsed.TotalMilliseconds; } }

        /// <summary>Calls step with 0 to 1, eased, once per frame.</summary>
        public static void Run(object owner, double milliseconds, Action<double> step, Action done = null)
        {
            Stop(owner);
            if (moves.Count == 0 && byHand == null) CompositionTarget.Rendering += OnFrame;
            moves.Add(new Move { Owner = owner, Start = Now, Length = milliseconds, Step = step, Done = done });
            step(0);
        }

        public static void Stop(object owner)
        {
            moves.RemoveAll(m => m.Owner == owner);
        }

        /// <summary>For recordings: from now on time only passes here.</summary>
        public static void Advance(double milliseconds)
        {
            byHand = Now + milliseconds;
            Tick();
        }

        static void OnFrame(object sender, EventArgs e)
        {
            Tick();
            if (moves.Count == 0) CompositionTarget.Rendering -= OnFrame;
        }

        static void Tick()
        {
            foreach (var move in moves.ToArray())
            {
                if (!moves.Contains(move)) continue;
                double t = Math.Min(1, (Now - move.Start) / move.Length);
                move.Step(Ease(t));
                if (t < 1) continue;
                moves.Remove(move);
                if (move.Done != null) move.Done();
            }
        }

        static double Ease(double t)
        {
            return t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2;
        }
    }
}
