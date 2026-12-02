# Analog Compare Expandable v1.0

Part of **[Crestron Modules](https://github.com/Prophet6/Crestron-Modules)**.

Compares an expandable set of analogs to one reference and reports on the group. There is no per-channel feedback.

This project is not affiliated with Crestron Electronics.

| File | Role |
|------|------|
| `Analog Compare Expandable v1.0.usp` | SIMPL+ symbol. |
| `Analog Compare Expandable v1.0.html` | F1 help. Leave it next to the `.usp`. |

`Reference` is the level the group is compared to. `Value[1]` through `Value[64]` are the group. Expand the symbol to add values. A collapsed row is left out. A tied signal is included, even at `0d`. A row with nothing tied to it is left out.

`Tolerance` is the match window around `Reference`. `0d` means an exact match. Comparisons use the full analog scale, including values above `32767d`.

Each value is below the window, inside it, or above it.

| Feedback | High when |
|----------|-----------|
| `All_Match_FB` / `Any_Match_FB` / `None_Match_FB` | Every value matches, at least one matches, or none match. |
| `Mixed_FB` | Some match and some do not. |
| `All_Above_FB` / `Any_Above_FB` / `None_Above_FB` | Same three outcomes for values above the window. |
| `All_Below_FB` / `Any_Below_FB` / `None_Below_FB` | Same three outcomes for values below the window. |
| `All_Same_FB` | The highest and lowest values are within `Tolerance` of each other. |
| `Values_Differ_FB` | The spread is wider than `Tolerance`. |

`Match_Count`, `Above_Count`, and `Below_Count` add up to `Channel_Count`. `Min_Value`, `Max_Value`, and `Spread` describe the group. With no `Value` row defined, every feedback is low and every count is `0`.

3-Series and 4-Series.
