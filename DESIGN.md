---
name: HD2QD Lobby Browser
description: A tactical ledger for choosing a Helldivers 2 public lobby inside HD2QD.
colors:
  ground-900: "#0C0E11"
  ground-700: "#1A1D21"
  grid: "#30353C"
  ink: "#F2EFE4"
  muted: "#A9A596"
  caution-tape: "#FFD23F"
  tape-ink: "#14120A"
  focus-blue: "#5AAAFF"
typography:
  title:
    fontFamily: "Bahnschrift, Microsoft YaHei UI"
    fontSize: "14px"
    fontWeight: 600
    lineHeight: 1.3
  body:
    fontFamily: "Bahnschrift, Microsoft YaHei UI"
    fontSize: "14px"
    fontWeight: 600
    lineHeight: 1.3
  label:
    fontFamily: "Bahnschrift, Microsoft YaHei UI"
    fontSize: "12px"
    fontWeight: 600
    lineHeight: 1.3
  note:
    fontFamily: "Bahnschrift, Microsoft YaHei UI"
    fontSize: "12px"
    fontWeight: 400
    lineHeight: 1.4
rounded:
  sharp: "0px"
spacing:
  hair: "1px"
  xs: "4px"
  sm: "8px"
  md: "12px"
  lg: "16px"
  xl: "20px"
components:
  button-ghost:
    backgroundColor: "transparent"
    textColor: "{colors.ink}"
    rounded: "{rounded.sharp}"
    padding: "8px 0px"
    height: "34px"
  button-primary:
    backgroundColor: "{colors.caution-tape}"
    textColor: "{colors.tape-ink}"
    rounded: "{rounded.sharp}"
    padding: "20px 0px"
    height: "40px"
  chip-toggle:
    backgroundColor: "transparent"
    textColor: "{colors.ink}"
    rounded: "{rounded.sharp}"
    padding: "8px 0px"
    height: "34px"
  chip-toggle-selected:
    backgroundColor: "{colors.caution-tape}"
    textColor: "{colors.tape-ink}"
    rounded: "{rounded.sharp}"
    padding: "8px 0px"
    height: "34px"
  tick:
    backgroundColor: "{colors.ground-900}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sharp}"
    size: "20px"
  input-search:
    backgroundColor: "{colors.ground-700}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sharp}"
    padding: "10px 0px"
    height: "34px"
  card:
    backgroundColor: "{colors.ground-700}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sharp}"
    padding: "14px"
  menu-item:
    backgroundColor: "{colors.ground-700}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sharp}"
    padding: "16px 8px"
---

# Design System: HD2QD Lobby Browser

## Overview

**Creative North Star: "战术台账 / Tactical Ledger"**

The browser is a ledger left open on the desk: dense, flat, and readable at a glance. It does not perform for the player; it presents the facts needed to pick a lobby and get out of the way of the one action that matters. Every surface is drawn from the HD2QD manager's own vocabulary — the same dark grounds, the same grid hairlines, the same tape-yellow signal — so a tab of the manager never reads as a foreign window pasted on top.

Density is deliberate. The filter row is one line, the table is one card, and the bottom bar holds a status stack and a single primary action. Space is spent on separating groups, not on decorating them: 8px between controls, 12–16px between groups, 18–20px around the content. Typography carries hierarchy through size and weight, never through color tricks. Caution Tape Yellow marks what is active or actionable; everything else stays in the neutral ramp.

This is an Operate surface inside a native desktop host. Native affordances, keyboard focus, and the manager's theme win over expression. Every rule below is binding for later UI changes: a new control should look as if the manager had shipped it.

**Key Characteristics:**
- Two flat grounds, one hairline colour, one signal colour, zero radii.
- One primary action per surface, always at the right edge.
- Compact labels with full-sentence tooltips; counts and estimates are data, not decoration.
- Popups are the same card as the table, not a new visual world.
- Focus and hover use the same tokens everywhere, including chips and ticks.

## Colors

The palette is the manager's dark theme, copied exactly so the fallback window matches the host. Caution Tape Yellow is a warning-tape signal, not a soft accent: it can occupy a whole active chip or the Join button, and that concentration is the point.

### Primary
- **Caution Tape Yellow** (`#FFD23F`): the single interactive signal — primary action, selected chip/tick, active switch, the determinate progress fill, and live counts that deserve attention. Its paired foreground is Tape Ink (`#14120A`), never Ink.

### Neutral
- **Ground 900** (`#0C0E11`): the host's ground. The plugin must not paint it again; the manager's acrylic/desktop shows through.
- **Ground 700** (`#1A1D21`): cards, popup shells, and the search field.
- **Grid** (`#30353C`): every 1px border and hairline. No heavier divider exists.
- **Ink** (`#F2EFE4`): body and label text on dark surfaces.
- **Muted** (`#A9A596`): secondary text, counts, placeholder hints, and inactive row detail.
- **Focus Blue** (`#5AAAFF`): keyboard focus ring only. It never becomes a selected-state colour.

### Named Rules

**The One Signal Rule.** Caution Tape Yellow means "this is active or this is the action." Never use it for a heading, a static label, or a decorative band.

**The Two-Ground Rule.** Only Ground 900 and Ground 700 exist as surfaces. Depth comes from the hairline, not from a third fill.

**The Ink-on-Tape Rule.** Text on Caution Tape Yellow is always Tape Ink (`#14120A`). Ink on yellow is unreadable and is not a variant.

## Typography

**Display/Body Font:** Bahnschrift, with Microsoft YaHei UI for Chinese and as fallback.
**Data Font:** Cascadia Mono, Consolas, Microsoft YaHei UI, reserved for values that are measurements or codes.

The pairing is utilitarian and compact: Bahnschrift's squared forms carry the ledger voice, and the type system uses four real roles rather than one size per screen.

### Hierarchy
- **Title** (600, 14px, 1.3): popup headings and card headings.
- **Body** (600, 14px, 1.3): buttons, chips, ticks, and primary table text.
- **Label** (600, 12px, 1.3): column headers, switch words, and small action buttons.
- **Note** (400, 12px, 1.4): status, progress detail, body copy, picker counts, and empty states. Notes on dark surfaces are Muted, never gray.

### Named Rules

**The Four-Role Rule.** No UI change introduces a new font size for an existing role. If text does not fit one of the four roles, shorten the copy or add a tooltip instead of shrinking it.

**The Ellipsis Rule.** Any fixed-width text that can grow uses `CharacterEllipsis` and carries a ToolTip with the full value. Truncation without recovery is a defect.

## Layout

The root keeps a 20px horizontal and 18px vertical gutter and a 1120px minimum width. Four rows stack in order: the filter line, the table card, the bottom bar, and the progress hairline. The progress hairline bleeds past the gutters with negative margins so it reaches the real edge without taking layout height from Join.

The filter line is one `WrapPanel` of short menus, a hairline, four switches, and a right-docked Refresh. The table is one card with a 34px header row, a 1px rule, and scrolling rows. The bottom bar is a status/detail stack on the left with About and the single primary Join on the right. The stack survives an idle scan; the bar and its 18px bottom frame never move.

Popups open 6px below their anchor (Above only for About), are anchored to the control that opened them, and only one float is open at a time. Their body is 330px for pickers, 336px for presets, and 360px for About. Long lists scroll in one axis; they never wrap the popup into a tall wall.

About-card link labels are the hyperlink themselves (for example `原作者 QLongYan（B 站）` / `Original author QLongYan (Bilibili)`); there is no trailing colon, no extra Open/打开 word and no raw URL. The URL lives in `NavigateUri` and the click handler; the tooltip names the destination. Keep this so the 360px card does not turn into a wall of wrapped addresses.

The first section heading in the About card sits 10px below the card title; later sections use the 1px rule with 10px margins above and below. Do not collapse these two lines into one block.

## Elevation & Depth

The system is flat and tonal. Cards sit one ground above the host and are separated by a 1px Grid line. There are no card shadows and no layered surfaces beyond Ground 900 and Ground 700.

The only shadow in the system is the primary button's own yellow glow (`#FFD23F`, blur 14, zero offset, opacity 0.35). It marks the one action, not elevation.

**The Flat-by-Default Rule.** A new surface gets a hairline, not a shadow. If it needs a shadow to be understood, the hierarchy is wrong.

## Shapes

Zero radius everywhere. Controls are rectangles bounded by a 1px Grid line; the checked state replaces that line and fill with Caution Tape Yellow instead of rounding a corner. The progress track is a 6px bar that reaches the edge; the scan slider is a 4px rail with a 14×18px yellow thumb. Scrollbars are 10px with a Grid thumb. No pill, no chamfer, no inset corner.

## Components

Reusable parts live in two places: the style dictionary in `src/Ui.xaml` (the fallback copy of the manager's own styles) and the shared factories in `src/Chrome.cs`. A new repeated UI part goes into one of those, not into a local one-off.

### Ghost Button
- **Use:** filter menus, About, small actions inside a card.
- **Shape:** 1px Grid border, zero radius, `MinHeight` 34 for row menus and 26 for card actions.
- **States:** hover turns the label Caution Tape Yellow and the border Muted; keyboard focus turns the border Focus Blue; disabled is 40% opacity.

### Primary Button
- **Use:** Refresh and Join — the only two, one per surface.
- **Shape:** filled Caution Tape Yellow, Tape Ink text, bold, zero border, `MinHeight` 40.
- **States:** hover swaps the fill to Ink; disabled is 40% opacity; the yellow glow stays part of its identity.

### Toggle Chip and Chip
- **Use:** the four row switches (ToggleButton) and sector chips inside a picker (CheckBox).
- **Shape:** 1px Grid border, 34px tall, 8px horizontal padding; short word, full sentence in the ToolTip.
- **States:** selected = Caution Tape Yellow fill with Tape Ink text; hover = Grid fill; focus = Focus Blue border; disabled = 40% opacity. Both controls use the same tokens even though WPF needs two target types.

### Tick
- **Use:** every row in a picker.
- **Shape:** a 20×20 Ground 900 square with a 1px Grid border and a dark checkmark, 12px gap to its label.
- **States:** checked = Caution Tape Yellow fill with the mark visible; hover = Ink border; focus = Focus Blue border; disabled = 40% opacity. Long labels use CharacterEllipsis and a ToolTip.

### Search Field
- **Use:** the search line of every picker.
- **Shape:** Ground 700 fill, 1px Grid border, 34px tall, 10px horizontal padding, hint inside while empty.
- **States:** hover = Muted border, focus = Focus Blue border, caret = Ink.

### Card
- **Use:** the table, every popup, and the presets list.
- **Shape:** Ground 700 fill, 1px Grid border, zero radius; 14px padding for popups and the table, 10px for the presets card.
- **Rule:** one card per surface. No card inside a card.

### Popup
- **Use:** every menu and picker.
- **Shape:** anchored 6px from its trigger, transparent backing, no animation, one card inside.
- **Behavior:** only one popup or menu open at a time; reopening on the same control keeps the current filters.

### Small Action
- **Use:** picker bulk actions and the Load/Delete pair on a preset row.
- **Shape:** 26px tall Ghost button, 12px label, 8px horizontal padding, 4px left gap.
- **Rule:** small actions sit on the same baseline as the text they act on; one line per preset.

### Hairline
- **Use:** between filter groups, under a card heading, and above the table columns.
- **Shape:** 1px Grid line, 18px tall when vertical and full width when horizontal.
- **Rule:** a divider never gets thicker to gain emphasis.

### Status and Note
- **Use:** status line, progress detail, empty state, picker counts, body copy.
- **Shape:** 12px regular Muted text; ellipsis with a ToolTip when width is fixed; wrapping only in the centred empty state.
- **Rule:** the status and the current operation are one stack; they never push the primary button.

## Do's and Don'ts

### Do:
- **Do** reuse `Theme.Card`, `Chrome.Popup`, `Chrome.Action`, `Chrome.Rule`, `Chrome.Title`, and `Chrome.Note` before writing a new control.
- **Do** add a repeated visual pattern to `Ui.xaml` or `Chrome.cs` on its second use, and migrate every existing instance in the same change.
- **Do** keep every control inside the four type roles and the eight colour tokens above.
- **Do** give every interactive control hover, focus, disabled, and (when it loads) busy states.
- **Do** re-filter the rows already on screen when a row switch changes; the same rule must also hold in the scan process before it sends a batch.
- **Do** label any count that exceeds the selected control value with the source of the extra, e.g. `总计扫描 15（+3 变种）`.
- **Do** keep the first filter line to one row and the bottom bar's 18px frame intact at every window size.
- **Do** verify a UI change with a rendered capture at the shipped window size and with the manager's resources present, not only with the fallback styles.

### Don't:
- **Don't** paint Ground 900 on the content root — the manager already paints it, and a second layer reads as a black hole beside the margin.
- **Don't** introduce a radius, a card shadow, a third surface colour, or a second accent.
- **Don't** use Caution Tape Yellow as decoration or Ink text on it.
- **Don't** hide a user action in a right-click menu, a configuration file, or a hidden command; if it is a feature, give it a visible control.
- **Don't** truncate text without `CharacterEllipsis` and a ToolTip, or let a floating layer sit behind the bottom bar.
- **Don't** add animation that does not describe state; determinate motion eases toward its target and indeterminate motion enters and exits the edges.
