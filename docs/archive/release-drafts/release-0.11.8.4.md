## Tooltips name the row; the popup carries the detail

Hovering a map row used to open a paragraph: name, resolution, download size, free space, what the cache
is converted to and how it is used. That was the confirm dialog read twice, and the line that mattered got
buried - especially since each row header already prints the name, resolution and download size.

- Map and cache tooltips are now one line each: where the map comes from, whether a copy is already on
  disk, or how much space an installed cache uses.
- Source, free space, conversion and usage stay in the confirm popup, which now also opens with the map's
  one-line description. The 8K entry still explains that its gain shows in a deep zoom print, so the
  distinction that stopped being obvious at 0.11.8.0 has not been edited away.
- The Robbins overlay rows were trimmed on the same rule; its download and removal popups already carried
  every number.

Built against N.I.N.A. 3.0.0 on Windows. Suites at this commit: 44 core, 213 panel.
