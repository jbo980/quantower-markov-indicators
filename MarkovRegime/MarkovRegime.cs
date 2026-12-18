// Markov Regime Indicator for Quantower
// Classifies 5-min returns into 5 states (Crash/Decline/Neutral/Rally/Surge),
// builds a rolling transition matrix, and forecasts decline probability.
// Drop on a 5-min chart — the indicator uses native bar data.

using System;
using System.Collections.Generic;
using System.Drawing;
using TradingPlatform.BusinessLayer;

namespace MarkovRegime
{
    public class MarkovRegime : Indicator
    {
        // ── Input Parameters ────────────────────────────────────────────

        [InputParameter("Lookback Bars", 0, 20, 500, 10, 0)]
        public int lookbackBars = 200;

        [InputParameter("Forecast Horizon (bars)", 1, 1, 10, 1, 0)]
        public int forecastHorizon = 3;

        [InputParameter("Block Threshold (%)", 2, 10, 80, 5, 0)]
        public int blockThresholdPct = 40;

        [InputParameter("Crash Threshold (%)", 3)]
        public double crashThresh = -0.08;

        [InputParameter("Decline Threshold (%)", 4)]
        public double declineThresh = -0.02;

        [InputParameter("Rally Threshold (%)", 5)]
        public double rallyThresh = 0.02;

        [InputParameter("Surge Threshold (%)", 6)]
        public double surgeThresh = 0.08;

        // ── Constants ───────────────────────────────────────────────────

        private const int N_STATES = 5;
        private static readonly string[] STATE_LABELS = { "CRASH", "DECLINE", "NEUTRAL", "RALLY", "SURGE" };

        // Line indices
        private const int LINE_DECLINE_PROB = 0;    // P(decline) — main signal
        private const int LINE_REGIME = 1;           // Current regime state (0-4 scaled to 0-100)

        // State colors
        private static readonly Color COLOR_CRASH   = Color.FromArgb(255, 60, 60);     // Red
        private static readonly Color COLOR_DECLINE  = Color.FromArgb(255, 140, 50);    // Orange
        private static readonly Color COLOR_NEUTRAL  = Color.FromArgb(150, 150, 150);   // Gray
        private static readonly Color COLOR_RALLY    = Color.FromArgb(80, 200, 120);    // Green
        private static readonly Color COLOR_SURGE    = Color.FromArgb(50, 150, 255);    // Blue

        private static readonly Color[] STATE_COLORS = { COLOR_CRASH, COLOR_DECLINE, COLOR_NEUTRAL, COLOR_RALLY, COLOR_SURGE };

        // ── Constructor ─────────────────────────────────────────────────

        public MarkovRegime() : base()
        {
            Name = "Markov Regime";
            Description = "Markov chain regime detector with decline probability forecast. Use on 5-min bars.";
            SeparateWindow = true;

            // P(decline) line — main output, cyan solid
            AddLineSeries("P(Decline)", Color.FromArgb(55, 219, 186), 2, LineStyle.Solid);

            // Regime state — histogram, colored per state
            AddLineSeries("Regime", Color.FromArgb(100, 100, 100), 1, LineStyle.Histogramm);
        }

        // ── Lifecycle ───────────────────────────────────────────────────

        protected override void OnInit()
        {
            // Block threshold reference line
            AddLineLevel(blockThresholdPct, $"Block ({blockThresholdPct}%)", Color.FromArgb(255, 80, 80), 1, LineStyle.Dash);

            // 50% midline
            AddLineLevel(50, "50%", Color.FromArgb(80, 80, 80), 1, LineStyle.Dot);

            // Zero line for regime histogram
            AddLineLevel(0, "", Color.FromArgb(60, 60, 60), 1, LineStyle.Dot);
        }

        protected override void OnUpdate(UpdateArgs args)
        {
            if (this.Symbol == null) return;

            // Need at least lookback+1 bars to build returns and matrix
            int minBars = Math.Min(lookbackBars, 21) + 1;
            if (this.Count < minBars) return;

            // Determine how many bars back we can go (up to lookback)
            int available = Math.Min(this.Count, lookbackBars + 1);

            // ── Build return states from bar closes ──
            int[] states = new int[available - 1];
            for (int i = 0; i < available - 1; i++)
            {
                // offset from current bar: available-1 is oldest, 0 is current
                int olderOffset = available - 1 - i;
                int newerOffset = available - 2 - i;

                double olderClose = GetPrice(PriceType.Close, olderOffset);
                double newerClose = GetPrice(PriceType.Close, newerOffset);

                if (olderClose <= 0 || double.IsNaN(olderClose) || double.IsNaN(newerClose))
                {
                    states[i] = 2; // default Neutral
                    continue;
                }

                double retPct = (newerClose - olderClose) / olderClose * 100.0;
                states[i] = ClassifyReturn(retPct);
            }

            // ── Build transition matrix ──
            double[,] T = BuildTransitionMatrix(states);

            // ── Current state = most recent return's classification ──
            int currentState = states[states.Length - 1];

            // ── Forecast decline probability ──
            double declineProb = CalcDeclineProbability(currentState, T);
            double probPct = declineProb * 100.0;

            // ── Set line values ──
            SetValue(probPct, LINE_DECLINE_PROB);

            // Regime histogram: scale state to 0-20 range so it sits at bottom
            double regimeVal = (currentState + 1) * 4.0; // Crash=4, Decline=8, Neutral=12, Rally=16, Surge=20
            SetValue(regimeVal, LINE_REGIME);

            // ── Color the P(decline) line ──
            if (probPct >= blockThresholdPct)
                LinesSeries[LINE_DECLINE_PROB].SetMarker(0, COLOR_CRASH);
            else if (probPct >= blockThresholdPct * 0.75)
                LinesSeries[LINE_DECLINE_PROB].SetMarker(0, COLOR_DECLINE);
            else
                LinesSeries[LINE_DECLINE_PROB].SetMarker(0, Color.FromArgb(55, 219, 186));

            // ── Color regime histogram bar by state ──
            LinesSeries[LINE_REGIME].SetMarker(0, STATE_COLORS[currentState]);
        }

        protected override void OnClear() { }

        // ── Markov Engine ───────────────────────────────────────────────

        private int ClassifyReturn(double returnPct)
        {
            if (returnPct <= crashThresh) return 0;     // Crash
            if (returnPct <= declineThresh) return 1;   // Decline
            if (returnPct <= rallyThresh) return 2;     // Neutral
            if (returnPct <= surgeThresh) return 3;     // Rally
            return 4;                                    // Surge
        }

        private double[,] BuildTransitionMatrix(int[] states)
        {
            double[,] T = new double[N_STATES, N_STATES];
            for (int i = 0; i < states.Length - 1; i++)
                T[states[i], states[i + 1]] += 1.0;

            for (int i = 0; i < N_STATES; i++)
            {
                double rowSum = 0;
                for (int j = 0; j < N_STATES; j++) rowSum += T[i, j];
                if (rowSum > 0)
                    for (int j = 0; j < N_STATES; j++) T[i, j] /= rowSum;
                else
                    for (int j = 0; j < N_STATES; j++) T[i, j] = 1.0 / N_STATES;
            }
            return T;
        }

        private double CalcDeclineProbability(int currentState, double[,] T)
        {
            double[,] power = MatIdentity(N_STATES);
            double maxProb = 0;
            for (int step = 0; step < forecastHorizon; step++)
            {
                power = MatMul(power, T);
                double prob = power[currentState, 0] + power[currentState, 1]; // Crash + Decline
                if (prob > maxProb) maxProb = prob;
            }
            return maxProb;
        }

        private static double[,] MatIdentity(int n)
        {
            double[,] I = new double[n, n];
            for (int i = 0; i < n; i++) I[i, i] = 1.0;
            return I;
        }

        private static double[,] MatMul(double[,] A, double[,] B)
        {
            int n = A.GetLength(0);
            double[,] C = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    double sum = 0;
                    for (int k = 0; k < n; k++) sum += A[i, k] * B[k, j];
                    C[i, j] = sum;
                }
            return C;
        }
    }
}
