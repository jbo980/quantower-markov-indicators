// 2-State Markov Chain Indicator for Quantower
// Computes P(Bull) — the probability of being in a bullish regime
// after projecting the transition matrix forward N steps.
//
// Default thresholds: Short block >52%, Long block <50%
// Designed on 5-min charts.
//
// Colors:
//   Green  = P(bull) above short-block threshold (bullish, don't short)
//   Red    = P(bull) below long-block threshold  (bearish, don't go long)
//   Cyan   = neutral zone (both directions OK)

using System;
using System.Drawing;
using TradingPlatform.BusinessLayer;

namespace Markov2State
{
    public class Markov2State : Indicator
    {
        // ── Input Parameters ────────────────────────────────────────────

        [InputParameter("Lookback (bars)", 0, 20, 500, 10, 0)]
        public int Lookback = 200;

        [InputParameter("Horizon (steps)", 1, 1, 10, 1, 0)]
        public int Horizon = 3;

        [InputParameter("Short Block Threshold (%)", 2, 40, 70, 1, 0)]
        public int ShortBlockPct = 52;

        [InputParameter("Long Block Threshold (%)", 3, 30, 60, 1, 0)]
        public int LongBlockPct = 50;

        // ── Constants ───────────────────────────────────────────────────

        private const int BEAR = 0;
        private const int BULL = 1;
        private const int LINE_PBULL = 0;

        // ── Colors ──────────────────────────────────────────────────────

        private static readonly Color COLOR_BULLISH = Color.FromArgb(80, 220, 120);   // green
        private static readonly Color COLOR_BEARISH = Color.FromArgb(255, 80, 80);    // red
        private static readonly Color COLOR_NEUTRAL = Color.FromArgb(0, 200, 255);    // cyan

        // ── Constructor ─────────────────────────────────────────────────

        public Markov2State() : base()
        {
            Name = "Markov 2-State";
            Description = "Bull/Bear regime detector. P(Bull) oscillator with Markov chain projection.";
            SeparateWindow = true;

            // P(Bull) line — cyan base, dynamically colored per bar
            AddLineSeries("P(Bull) %", COLOR_NEUTRAL, 2, LineStyle.Solid);
        }

        // ── Lifecycle ───────────────────────────────────────────────────

        protected override void OnInit()
        {
            // Reference lines
            AddLineLevel(50, "50%", Color.FromArgb(100, 128, 128, 128), 1, LineStyle.Dot);
            AddLineLevel(ShortBlockPct, $"Short Block {ShortBlockPct}%",
                Color.FromArgb(180, 255, 100, 100), 1, LineStyle.Dash);
            AddLineLevel(LongBlockPct, $"Long Block {LongBlockPct}%",
                Color.FromArgb(180, 100, 255, 100), 1, LineStyle.Dash);
        }

        protected override void OnUpdate(UpdateArgs args)
        {
            // Need Lookback+1 closes to classify Lookback bars of returns,
            // plus 1 more bar so the oldest bar has a "previous close" to compare
            if (Count < Lookback + 2) return;

            // ── Count transitions over the lookback window ──────────
            //
            // Bar offsets: 0 = current, 1 = previous, ..., N = N bars ago
            // State at offset i: BULL if close[i] > close[i+1], else BEAR
            // Transition: state at offset (i+1) -> state at offset (i)
            //             (older bar's state -> newer bar's state)
            //
            // We walk from oldest (offset = Lookback) to newest (offset = 1)

            int bb = 0, bB = 0, Bb = 0, BB = 0;
            int prevState = -1;

            for (int i = Lookback; i >= 1; i--)
            {
                double closeI   = GetPrice(PriceType.Close, i);
                double closePre = GetPrice(PriceType.Close, i + 1);
                int state = (closeI > closePre) ? BULL : BEAR;

                if (prevState >= 0)
                {
                    // prevState -> state (forward in time)
                    if      (prevState == BEAR && state == BEAR) bb++;
                    else if (prevState == BEAR && state == BULL) bB++;
                    else if (prevState == BULL && state == BEAR) Bb++;
                    else                                         BB++;
                }
                prevState = state;
            }

            // ── Current bar state ───────────────────────────────────
            double curClose  = GetPrice(PriceType.Close, 0);
            double prev1Close = GetPrice(PriceType.Close, 1);
            int currentState = (curClose > prev1Close) ? BULL : BEAR;

            // ── Build 2x2 transition matrix ─────────────────────────
            int bearTotal = bb + bB;
            int bullTotal = Bb + BB;

            // T[from, to]
            double t00, t01, t10, t11;

            if (bearTotal > 0)
            {
                t00 = (double)bb / bearTotal;   // Bear -> Bear
                t01 = (double)bB / bearTotal;   // Bear -> Bull
            }
            else
            {
                t00 = 0.5; t01 = 0.5;
            }

            if (bullTotal > 0)
            {
                t10 = (double)Bb / bullTotal;   // Bull -> Bear
                t11 = (double)BB / bullTotal;   // Bull -> Bull
            }
            else
            {
                t10 = 0.5; t11 = 0.5;
            }

            // ── Matrix power T^Horizon ──────────────────────────────
            // For a 2x2 matrix, exponentiation by squaring
            // result[currentState, BULL] = P(bull after Horizon steps)

            // Pack into arrays for matpow
            double r00 = 1, r01 = 0, r10 = 0, r11 = 1; // identity
            double b00 = t00, b01 = t01, b10 = t10, b11 = t11;
            int pow = Horizon;

            while (pow > 0)
            {
                if ((pow & 1) == 1)
                {
                    // result = result * base
                    double n00 = r00 * b00 + r01 * b10;
                    double n01 = r00 * b01 + r01 * b11;
                    double n10 = r10 * b00 + r11 * b10;
                    double n11 = r10 * b01 + r11 * b11;
                    r00 = n00; r01 = n01; r10 = n10; r11 = n11;
                }
                // base = base * base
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
                pBull = r01 * 100.0;    // row 0 (Bear), col 1 (Bull)
            else
                pBull = r11 * 100.0;    // row 1 (Bull), col 1 (Bull)

            // ── Output ──────────────────────────────────────────────
            SetValue(pBull, LINE_PBULL);

            // Dynamic coloring
            if (pBull > ShortBlockPct)
                LinesSeries[LINE_PBULL].SetMarker(0, COLOR_BULLISH);
            else if (pBull < LongBlockPct)
                LinesSeries[LINE_PBULL].SetMarker(0, COLOR_BEARISH);
            else
                LinesSeries[LINE_PBULL].SetMarker(0, COLOR_NEUTRAL);
        }

        protected override void OnClear()
        {
            // Nothing to clean up
        }
    }
}
