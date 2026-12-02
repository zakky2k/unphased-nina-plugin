## The manual route says where the file goes, and who deletes it afterwards

Two things were wrong with fetching a map yourself. The folder the popup hands over for it does not exist
on a profile that has never installed a map - it is created by the first install - and the popup you meet
once the file is in place still read like a download pitch.

- Above the folder box the popup now says the folder may need creating, that the downloaded file goes into
  it, and that the way back is to cancel the window and choose the same map again.
- Once the file is there, the popup changes shape: no source link, no folder box, no description
  paragraph. What is left is the exact file that will be read, the free space needed, and the SHA-256 check
  that runs before anything is converted.
- Your question about cleanup, answered in the popup itself: **Unphased deletes the file you placed as soon
  as the conversion succeeds**, so there is nothing to remove by hand. If the fingerprint does not match,
  nothing is installed and your file stays exactly where it is.

Built against N.I.N.A. 3.0.0 on Windows. Suites at this commit: 44 core, 214 panel.
