# Quantower Markov Chain Indicators

Five Markov chain regime indicators for the [Quantower](https://www.quantower.com/) trading platform, written in C#.

Each one does the same basic job. It labels every bar with a state, counts how often one state follows another over a lookback window, turns those counts into a transition matrix, and raises that matrix to a power to project a few bars ahead. The result is plotted as a probability in a separate window under the chart.

The five differ in how many states they use, how much each bar counts, and how they handle thin data.

## At a glance

| Indicator | States | How a bar is counted | Current state read from | Thin-data handling | Output | Default lookback |
|---|---|---|---|---|---|---|
| [Markov2State](Markov2State/Markov2State.cs) | 2 (Bull / Bear) | Every bar counts 1 | Forming bar | Row with no data falls back to 50/50 | P(Bull) %, coloured by two thresholds | 200 |
| [Markov2StateWeighted](Markov2StateWeighted/Markov2StateWeighted.cs) | 2 | Weighted by the bar's move in price points | Forming bar | 50/50 fallback | P(Bull) % plus an SMA of it | 200 |
| [Markv2](Markv2/Markv2.cs) | 2 | Weighted by the bar's move in price points | Last closed bar (switchable) | Laplace prior α in every cell | P(Bull) % plus an SMA of it | 200 |
| [MkvWV2](MkvWV2/MkvWV2.cs) | 2 | Weighted by the bar's percentage return | Forming bar | 50/50 fallback | P(Bull) % plus an SMA of it | 25 |
| [MarkovRegime](MarkovRegime/MarkovRegime.cs) | 5 (Crash / Decline / Neutral / Rally / Surge) | Every bar counts 1 | Forming bar | Row with no data falls back to 1/5 each | P(Decline) % plus a regime histogram | 200 |

All five default to a horizon of 3 bars.

## The shared method (the four 2-state indicators)

1. **State.** A bar is Bull if its close is above the previous close. Otherwise it is Bear. A bar that closes unchanged counts as Bear.
2. **Transitions.** Walking the lookback window from oldest to newest, each pair of neighbouring bars adds to one of four cells: Bear→Bear, Bear→Bull, Bull→Bear, Bull→Bull.
3. **Matrix.** Each row is divided by its total, which gives the 2×2 transition matrix T.
4. **Projection.** T is raised to the power `Horizon` by repeated squaring. The plotted value is the entry for "start in the current state, end in Bull", shown as a percentage.

A reading above 50 means that, in the lookback window, the current state has more often led to up-closes `Horizon` bars later than to down-closes.

## How each one differs

### Markov2State: the baseline

Every transition counts as 1, so a one-tick bar and a fifty-point bar have equal say. The line changes colour against two inputs:

- green above the **Short Block Threshold** (default 52%)
- red below the **Long Block Threshold** (default 50%)
- cyan in between

It was built as a filter for another strategy: block shorts when the line is green and block longs when it is red. It has no smoothing line.

### Markov2StateWeighted: big bars count more

The same chain, but each transition adds a weight based on the size of the bar that caused it, measured in price points:

| Weight method | Formula | Effect |
|---|---|---|
| Sqrt | √\|close − prevClose\| | moderate emphasis on big bars |
| Linear (default) | \|close − prevClose\| | proportional to bar size |
| Log | ln(1 + \|close − prevClose\|) | gentlest emphasis |

It drops the threshold colouring and adds an optional SMA of the P(Bull) line (default 5 bars, 0 turns it off).

Because the weight is in price points, the same percentage move weighs more on a high-priced symbol than on a low-priced one, and more at a high price level than at a low one.

### Markv2: smoothed and flicker-free

Markov2StateWeighted with two changes.

- **Laplace prior.** Every cell of the matrix starts at α (default 1.0) instead of 0. A transition that never appeared in the window is treated as unlikely, not impossible, and a row can never be empty, so the 50/50 fallback is gone. α is in the same units as the weights. With Linear weighting, α = 1 is the same as one extra 1-point bar in each cell.
- **Last-closed-bar mode.** By default the current state comes from the last closed bar, so the line only changes when a bar closes. The other three 2-state indicators read the forming bar, so they can flip back and forth while the bar is still trading. An input switches Markv2 back to the forming bar.

### MkvWV2: works the same on any symbol

Markov2StateWeighted with the weight changed from price points to **percentage return**: |close − prevClose| ÷ prevClose. A 0.1% move adds the same weight on any symbol at any price level, which fixes the scale problem noted above.

Other differences from Markv2:

- no Laplace prior (it uses the 50/50 fallback for an empty row)
- reads the forming bar, with no last-closed-bar option
- default lookback is 25 bars, not 200, so it reacts much faster and is much noisier

### MarkovRegime: five states, downside only

The only one that is not Bull/Bear. Each bar's percentage return is sorted into five states:

| State | Bar return (default thresholds) |
|---|---|
| Crash | ≤ −0.08% |
| Decline | −0.08% to −0.02% |
| Neutral | −0.02% to +0.02% |
| Rally | +0.02% to +0.08% |
| Surge | above +0.08% |

The thresholds are inputs and were sized for 5-minute bars. Transitions are counted equally, as in Markov2State.

The output is also different. It plots **P(Decline)**: the chance of being in Crash or Decline. It checks every step from 1 to `Horizon` and plots the highest of them, where the 2-state indicators plot only the final step. The line turns red at the **Block Threshold** (default 40%) and orange at three quarters of it.

A histogram at the bottom of the pane shows the current state by colour and height (Crash 4, Decline 8, Neutral 12, Rally 16, Surge 20).

With five states there are 25 cells to fill from the same 200 bars, so the rare rows (Crash, Surge) rest on few observations and their probabilities jump around more.

## Which one to pick

- To learn the idea, start with **Markov2State**. It is the shortest and has the most comments.
- For one indicator across several symbols, use **MkvWV2**.
- For a line that holds still between bar closes, use **Markv2**.
- For downside risk with more detail than up/down, use **MarkovRegime**.

## Installing

Each folder holds one `.cs` file. To build one:

1. Create an indicator project with Quantower's Visual Studio extension (Quantower Algo), or make a class library that targets .NET 8 and references `TradingPlatform.BusinessLayer.dll` from your Quantower install folder (`TradingPlatform\<version>\bin`).
2. Replace the generated `.cs` file with the one from this repo. Keep the project name the same as the class name.
3. Build to `Settings\Scripts\Indicators\<Name>` under your Quantower folder.
4. In Quantower, add the indicator to a chart from the Indicators list.

## License

Released under the [MIT License](LICENSE).

## Disclaimer

This code is shared for educational purposes. It is not investment advice or a recommendation to trade. A transition matrix describes what happened in the lookback window and says nothing certain about what happens next. No performance is claimed or implied.
