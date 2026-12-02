## A map you fetched yourself can be handed back

The download popup has always given you the source link for the larger NASA maps, but nothing ever read a
file you placed in that folder yourself: installed state was judged only on the converted cache, so
pressing Download started the fetch again from zero - awkward for the 2.4 GiB mosaic on a slow link.

- If the published file name is already sitting in the cache folder, that map's menu row offers to verify
  and install what is there instead of downloading it, and its tooltip says so.
- The popup names the exact file it found and the folder it was found in, and warns that the file is
  discarded once the conversion succeeds - the one part of this that removes something you put there.
- Nothing is trusted on its file name. The published byte length is checked first, then the pinned
  SHA-256 across the whole file. A mismatch installs nothing, leaves your file where it is and reports
  "That file did not match".
- Conversion reuses the existing local pipeline, so the tiled mosaics and the JPEG caches come out
  identical to a downloaded install.

Built against N.I.N.A. 3.0.0 on Windows. Suites at this commit: 44 core, 212 panel.
