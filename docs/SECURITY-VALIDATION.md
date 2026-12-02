# Unphased Nights security validation

**Reviewed 2026-12-02** · `main` at `8cb3299` · Local release checked separately: `v0.11.13.0` Beta (`9d51242`)

The review covered the plugin and astronomy core, N.I.N.A. integration, local settings, network and file inputs, lunar converters and registration tools, and the Windows build, packaging and deployment scripts. It included the in-progress sector registration script in the working tree. Commit `052ff49` fixed the medium-severity manual import finding. Four low-severity findings remain open. The release verification below refers to the published Beta archive from before the fix.

## Findings

| Priority | Finding | Recommended change |
| --- | --- | --- |
| Medium · Fixed | **Manual photo imports could exhaust host resources.** The north importer had no archive size limit, ZIP entry reads used unbounded copies, and WPF opened bitmap tiles before their dimensions were checked. [Shared archive checks](../src/UnphasedNina/Features/atlas/LunarPhotoArchive.cs), [staged import](../src/UnphasedNina/Features/atlas/LunarPolarPhoto.cs) | The fix bounds archive size, directory size and decompression, and validates PNGs before WPF decoding. |
| Low | **Manual `.tiles` imports validate structure without authenticating the imagery.** The north manifest repeats expected source hashes. The importer compares those declarations and validates geometry and tiles, while the actual tile payload has no independently trusted digest. Regional imports also check structure and geometry. A structurally valid substitute can appear under the normal map credit. [North verification](../src/UnphasedNina/Features/atlas/LunarPolarPhoto.cs#L201), [regional validation](../src/UnphasedNina/Features/atlas/LunarPolarPhoto.cs#L141) | For distributed caches, verify the whole archive against a trusted digest or a signed manifest before decoding. Identify locally generated imports as user-supplied in the confirmation dialog. |
| Low | **The bulk WAC archive downloader checks identity and size, then prints an unchecked hash.** It resumes from an existing `.part` file without recording the remote object revision. It can accept same-size corruption or a partial assembled across revisions if the PDS header still matches. This affects the development archive pipeline. [WAC downloader](../tools/Get-WacEmpSources.ps1#L88) | Retain a strong server validator for partial downloads and compare it on resume. Verify complete files against an independently trusted digest where one is available. Record the source URL and verification method with the archive entry. |
| Low | **Scripted deployment can leave a mixed installation on a copy failure.** The lock precheck is useful, but a later I/O failure during file-by-file copying can leave DLLs from different builds together. [Deployment copy loop](../build/Deploy-Plugin.ps1#L29) | Validate a complete staged install before replacing the active files. Keep a rollback path if replacement fails. |
| Low | **CI uses mutable action tags.** The Windows workflow has read-only repository permissions and runs the packaging checks. The action tags can move independently of the plugin commit. [Windows workflow](../.github/workflows/windows.yml#L8), [GitHub Actions security guidance](https://docs.github.com/en/actions/security-for-github-actions/security-guides/security-hardening-for-github-actions) | Pin the actions to reviewed commit SHAs and update those pins through normal dependency review. |

## Validation results

| Check | Result |
| --- | --- |
| Release test suites | **Passed after the fix.** 44 core and 266 plugin tests, including seven new regional rejection cases. |
| Prepared archive imports | **Passed after the fix.** Three explicit fixture tests covered the existing north cache, existing Copernicus WAC and Kaguya caches, and the native north converter's output. They verified rejection of oversize and incomplete north imports, preservation of the installed archive's hash and selection, and Copernicus import and switching. |
| NuGet advisories | **No matches** from nuget.org for the direct and transitive dependencies of the four solution projects or the standalone `reflect` tool. Restore warned about .NET Framework compatibility fallbacks for `ToastNotifications` and `VVVV.FreeImage` in the N.I.N.A. SDK graph. The inspected plugin ZIP ships neither package, and the plugin's photo-cache path uses WPF. [NuGet Audit coverage](https://learn.microsoft.com/en-us/nuget/concepts/auditing-packages) |
| Release integrity | **Passed.** The local `v0.11.13.0` archive matched its manifest SHA-256, contained exactly the expected six files, and carried the expected DLL version and source revision. |
| Lunar data tools | **Passed.** Bundled atlas validation and the WAC downloader's read-only `-Remaining -ListOnly` mode. The latter checked file sizes and PDS labels on completed files. |
| Tracked credential patterns | **No matches** in the tracked text at `HEAD` for the scanned private key, GitHub token, AWS access key and Slack token patterns. |
| Plugin boundaries | The built-in imagery fetch checks expected length and pinned SHA-256 before conversion, with bounded retries and a body-read timeout. Archive readers use named streams without extracting user-controlled paths. The planner reads framing target data for display and calculations, with no telescope motion call found in plugin code. |

## Manual import limits

- The north cache limit is **448 MiB** and the regional limit is **32 MiB**. The importer accepts the classic, single-disk ZIP layout emitted by the cache writers, with no archive comment. It checks the directory before indexing it, caps it at **128 KiB** and **362 entries**, and validates the exact tile count from the selected product's geometry.
- The embedded manifest is capped at **64 KiB**. Each tile's ZIP output is capped at `5 × width × height + 65,536` bytes. Reads are bounded by the validated entry size and reject a size mismatch.
- The reader checks the PNG signature, header dimensions and chunk boundaries before opening the PNG decoder. It rejects animated PNG chunks and metadata chunks that can decompress independently of the tile dimensions.
- Only a fully validated staged copy replaces the installed file. The regression tests check the installed bytes, selection and staging cleanup after rejection. Each full-coverage WAC product derives its file, directory and entry budgets from a fixed grid in the plugin catalogue. An equatorial 304 ppd package has at most 1,945 ZIP entries, including the manifest. The same per-tile and PNG checks apply.

Validation covered repository code, prepared fixtures, the local release copy and NuGet advisory results. Installed N.I.N.A. and Windows components, Python dependency advisories, publisher account controls and full Git history were outside the validation scope.
