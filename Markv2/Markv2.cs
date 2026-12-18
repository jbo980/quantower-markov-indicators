// Markv2 — 2-State Markov Chain Indicator (v2)
//
// Builds on Markov2StateWeighted with two upgrades:
//
//   1. Laplace prior (Bayesian smoothing)
//      Every transition cell starts at α instead of 0. This prevents the
//      degenerate uniform-fallback when lookback is small or a transition
//      type is absent. Rare transitions are "unlikely, not impossible."
//      α is in units of weight, so α=1 adds ~one weighted pseudo-transition
//      to each of the 4 cells. Raise α for more smoothing, lower for less.
//
//   2. Last-closed-bar mode for current state
//      By default, currentState is read from the last CLOSED bar
//      (Close[1] vs Close[2]) instead of the forming bar (Close[0] vs Close[1]).
//      That kills intrabar flicker — P(Bull) only changes on bar close.
//      Switch to "Live bar" if you want real-time updates that can flip
//      as the forming bar wiggles.
//
// All other behavior preserved from Markov2StateWeighted:
//   • Bar-size weighted transitions (Sqrt / Linear / Log)
//   • T^Horizon via exponentiation by squaring
//   • Optional SMA smoothing line

using System;
using System.Drawing;
using TradingPlatform.BusinessLayer;

namespace Markv2
{
    public class Markv2 : Indicator
    {
        // ── Input Parameters ────────────────────────────────────────────

        [InputParameter("Lookback (bars)", 0, 2, 500, 1, 0)]
        public int Lookback = 200;

        [InputParameter("Horizon (steps)", 1, 1, 10, 1, 0)]
        public int Horizon = 3;

        [InputParameter("Weight method", 2, variants: new object[]
        {
            "Sqrt",   0,
            "Linear", 1,
            "Log",    2,
        })]
        public int WeightMethod = 1;

        [InputParameter("SMA period (0=off)", 3, 0, 200, 1, 0)]
        public int SmaPeriod = 5;

        [InputParameter("Current state from", 4, variants: new object[]
        {
            "Live bar (flickers intrabar)", 0,
            "Last closed bar (stable)",     1,
        })]
        public int CurrentStateMode = 1;

        [InputParameter("Prior α (smoothing)", 5, 0.0, 10.0, 0.1, 2)]
        public double PriorAlpha = 1.0;

        // ── Constants ───────────────────────────────────────────────────

        private const int BEAR = 0;
        private const int BULL = 1;
        private const int LINE_PBULL  = 0;
        private const int LINE_SMA    = 1;
        private const int MODE_LIVE   = 0;
        private const int MODE_CLOSED = 1;

        // ── Colors ──────────────────────────────────────────────────────

        private static readonly Color COLOR_LINE = Color.FromArgb(0, 200, 255); // cyan

        // ── Constructor ─────────────────────────────────────────────────

        public Markv2() : base()
        {
            Name = "Markv2";
            Description = "2-state Markov regime detector with bar-size weighted transitions, " +
                          "Laplace-smoothed transition matrix, and last-closed-bar mode. " +
                          "Output is P(Bull) % projected Horizon bars ahead. " +
                          "Optional SMA smoothing (set SMA period = 0 to disable).";
            SeparateWindow = true;

            AddLineSeries("P(Bull) %",   COLOR_LINE, 2, LineStyle.Solid);
            AddLineSeries("P(Bull) SMA", COLOR_LINE, 2, LineStyle.Dash);

            AddLineLevel(50, "50%", Color.FromArgb(100, 128, 128, 128), 1, LineStyle.Dot);
        }

        // ── Lifecycle ───────────────────────────────────────────────────

        protected override void OnUpdate(UpdateArgs args)
        {
            // Need Lookback+2 bars for the transition loop; closed-bar mode
            // also reads Close[2], which is covered whenever Lookback >= 2.
            if (Count < Lookback + 2) return;

            // ── Weighted transition counting, seeded with Laplace prior ──
            // Each cell starts at α so empty cells stay strictly positive.
            double bb = PriorAlpha, bB = PriorAlpha;
            double Bb = PriorAlpha, BB = PriorAlpha;

            int prevState = -1;

            for (int i = Lookback; i >= 1; i--)
            {
                double closeI   = GetPrice(PriceType.Close, i);
                double closePre = GetPrice(PriceType.Close, i + 1);
                int state = (closeI > closePre) ? BULL : BEAR;

                if (prevState >= 0)
                {
                    double barMove = Math.Abs(closeI - closePre);
                    double w = ComputeWeight(barMove);

                    if      (prevState == BEAR && state == BEAR) bb += w;
                    else if (prevState == BEAR && state == BULL) bB += w;
                    else if (prevState == BULL && state == BEAR) Bb += w;
                    else                                         BB += w;
                }
                prevState = state;
            }

            // ── Current bar state ───────────────────────────────────
            // MODE_CLOSED: read the last closed bar (stable across ticks)
            // MODE_LIVE  : read the forming bar (can flip mid-bar)
            int refOffset = (CurrentStateMode == MODE_CLOSED) ? 1 : 0;
            double curClose   = GetPrice(PriceType.Close, refOffset);
            double prev1Close = GetPrice(PriceType.Close, refOffset + 1);
            int currentState  = (curClose > prev1Close) ? BULL : BEAR;

            // ── Build 2x2 transition matrix ─────────────────────────
            // Prior guarantees totals > 0, so no fallback branch needed.
            double bearTotal = bb + bB;
            double bullTotal = Bb + BB;

            double t00 = bb / bearTotal;   // Bear -> Bear
            double t01 = bB / bearTotal;   // Bear -> Bull
            double t10 = Bb / bullTotal;   // Bull -> Bear
            double t11 = BB / bullTotal;   // Bull -> Bull

            // ── Matrix power T^Horizon (exponentiation by squaring) ─
            double r00 = 1, r01 = 0, r10 = 0, r11 = 1; // identity
            double b00 = t00, b01 = t01, b10 = t10, b11 = t11;
            int pow = Horizon;

            while (pow > 0)
            {
                if ((pow & 1) == 1)
                {
                    double n00 = r00 * b00 + r01 * b10;
                    double n01 = r00 * b01 + r01 * b11;
                    double n10 = r10 * b00 + r11 * b10;
                    double n11 = r10 * b01 + r11 * b11;
                    r00 = n00; r01 = n01; r10 = n10; r11 = n11;
                }
                double m00 = b00 * b00 + b01 * b10;
                double m01 = b00 * b01 + b01 * b11;
                double m10 = b10 * b00 + b11 * b10;
                double m11 = b10 * b01 + b11 * b11;
                b00 = m00; b01 = m01; b10 = m10; b11 = m11;

                pow >>= 1;
            }

            // P(bull) = T^H[currentState, BULL]
            double pBull = (currentState == BEAR) ? r01 * 100.0 : r11 * 100.0;

            // ── Output ──────────────────────────────────────────────
            SetValue(pBull, LINE_PBULL);

            // ── Optional SMA smoothing over the P(Bull) line ────────
            if (SmaPeriod > 1 && Count >= SmaPeriod)
            {
                double sum = 0;
                int n = 0;
                for (int k = 0; k < SmaPeriod; k++)
                {
                    double v = LinesSeries[LINE_PBULL].GetValue(k);
                    if (!double.IsNaN(v)) { sum += v; n++; }
                }
                if (n > 0) SetValue(sum / n, LINE_SMA);
            }
        }

        // ── Weight function ─────────────────────────────────────────────

        private double ComputeWeight(double barMove)
        {
            if (barMove < 1e-12) return 1e-6;  // near-zero floor

            switch (WeightMethod)
            {
                case 0:  return Math.Sqrt(barMove);              // Sqrt
                case 1:  return barMove;                         // Linear
                case 2:  return Math.Log(1.0 + barMove);         // Log
                default: return Math.Sqrt(barMove);
            }
        }

        protected override void OnClear()
        {
        }
    }
}
