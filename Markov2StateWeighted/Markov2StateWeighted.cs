// 2-State Markov Chain Indicator — Bar-Size Weighted Transitions
// Extension of Markov2State: instead of equal-weight counting (count += 1),
// each transition is weighted by the bar's move magnitude.
//
// Weight methods:
//   Sqrt:   w = sqrt(|close - prevClose|)     — moderate emphasis on big bars
//   Linear: w = |close - prevClose|            — proportional to bar size (default)
//   Log:    w = log(1 + |close - prevClose|)   — compressed, gentler weighting
//
// Weighting lets larger bars carry more influence in the transition matrix,
// making regime probabilities more responsive to meaningful moves.

using System;
using System.Drawing;
using TradingPlatform.BusinessLayer;

namespace Markov2StateWeighted
{
    public class Markov2StateWeighted : Indicator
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

        // ── Constants ───────────────────────────────────────────────────

        private const int BEAR = 0;
        private const int BULL = 1;
        private const int LINE_PBULL = 0;
        private const int LINE_SMA   = 1;

        // ── Colors ──────────────────────────────────────────────────────

        private static readonly Color COLOR_LINE = Color.FromArgb(0, 200, 255);    // cyan

        // ── Constructor ─────────────────────────────────────────────────

        public Markov2StateWeighted() : base()
        {
            Name = "Markov 2-State Weighted";
            Description = "Bull/Bear regime detector with bar-size weighted transitions. " +
                          "Large bars carry more influence in the transition matrix. " +
                          "Optional SMA smoothing line (set SMA period = 0 to disable).";
            SeparateWindow = true;

            AddLineSeries("P(Bull) %",   COLOR_LINE, 2, LineStyle.Solid);
            AddLineSeries("P(Bull) SMA", COLOR_LINE, 2, LineStyle.Dash);

            AddLineLevel(50, "50%", Color.FromArgb(100, 128, 128, 128), 1, LineStyle.Dot);
        }

        // ── Lifecycle ───────────────────────────────────────────────────

        protected override void OnUpdate(UpdateArgs args)
        {
            if (Count < Lookback + 2) return;

            // ── Weighted transition counting ────────────────────────
            // Instead of integer counts, accumulate weighted sums.
            // Weight = f(|bar move|) where f depends on WeightMethod.

            double bb = 0, bB = 0, Bb = 0, BB = 0;
            int prevState = -1;

            for (int i = Lookback; i >= 1; i--)
            {
                double closeI   = GetPrice(PriceType.Close, i);
                double closePre = GetPrice(PriceType.Close, i + 1);
                int state = (closeI > closePre) ? BULL : BEAR;

                if (prevState >= 0)
                {
                    // Weight based on the bar that CAUSED this transition
                    // (the newer bar, at offset i)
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
            double curClose   = GetPrice(PriceType.Close, 0);
            double prev1Close = GetPrice(PriceType.Close, 1);
            int currentState = (curClose > prev1Close) ? BULL : BEAR;

            // ── Build 2x2 transition matrix ─────────────────────────
            double bearTotal = bb + bB;
            double bullTotal = Bb + BB;

            double t00, t01, t10, t11;

            if (bearTotal > 1e-12)
            {
                t00 = bb / bearTotal;   // Bear -> Bear
                t01 = bB / bearTotal;   // Bear -> Bull
            }
            else
            {
                t00 = 0.5; t01 = 0.5;
            }

            if (bullTotal > 1e-12)
            {
                t10 = Bb / bullTotal;   // Bull -> Bear
                t11 = BB / bullTotal;   // Bull -> Bull
            }
            else
            {
                t10 = 0.5; t11 = 0.5;
            }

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
            double pBull;
            if (currentState == BEAR)
                pBull = r01 * 100.0;
            else
                pBull = r11 * 100.0;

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
