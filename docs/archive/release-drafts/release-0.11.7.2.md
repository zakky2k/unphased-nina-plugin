### The print preview can fit the whole disk, and the flat Atlas prints as drawn

- **Fit full disk** now sits in the **Print preview** header of the Atlas print popup. It is the zoom
  group's **Fit** button doing the same thing: zoom back to one and centring reset. The preview
  redraws, the page follows, and the Atlas panel behind the popup is fitted too. The print crop has
  always been the live view, so the button changes the view rather than keeping a separate
  print-only crop you have to remember about.
- **A flat Atlas print opens on 0 % brightness.** The Atlas' own grey fills are the tones it prints
  in, so it now goes to paper exactly as drawn unless you raise it.
- **A photograph still opens on +12 %**, because paper prints a photo darker than a glowing screen.

Everything from 0.11.7.1 is still in this build: the label allowance counted per side of the
terminator (150 names per side at All detail), the paper orientation choice in the print options,
and the 0 % / +12 % / +25 % brightness stops.

**Install (N.I.N.A. 3.0 beta, Windows):** close N.I.N.A., unzip `UnphasedNina.0.11.7.2.zip` into
`%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Nights`, replacing the old files, and start N.I.N.A.
again. Settings are kept.
