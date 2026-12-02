### The download popup hands over its two values properly

The popup that offers a large NASA download tells you that you can fetch the file yourself and names the
folder it wants. Until now the folder was a label — impossible to select — so the instruction meant
retyping a path, and the source link meant drag-selecting a two-hundred-character URL.

- The **source link** and the **local folder** are both read-only text boxes: click-drag, Ctrl+A, Ctrl+C.
- Each has a **copy button** beside it, with its own short tooltip: the link one says to paste it into a
  browser, the folder one says to paste it into File Explorer to open the destination.
- The button is drawn (two sheets), not an icon font, so it looks the same on a machine without Segoe
  MDL2 assets, and it answers with a tick for a moment so the press is visible.
- If another process is holding the clipboard, the button **selects the text instead** so Ctrl+C still
  works. The clipboard belongs to the desktop, so this happens in real life and is covered by a test.

Install over an existing copy from N.I.N.A.'s plugin installer, or drop the archive into
`%LOCALAPPDATA%\NINA\Plugins\3.0.0\Unphased Nights`. Tests: 44 core, 210 plugin.
