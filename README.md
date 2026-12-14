# Criterion Collection for Jellyfin

Based on the tested v1.0.3 plugin; targets Jellyfin 12.4 / .NET 10. Synchronizes a local CSV (title, year columns) into The Criterion Collection, additively. Existing CSV and XML are not bundled in release packages. Keep /config/criterion.csv on your server. New installations default to dry run.

## Publish
Pull the latest main before changing versions. Preserve the existing manifest.json. Increment Criterion.csproj and meta.json together, push to main, then run Actions > Build and publish plugin. The workflow downloads the published ZIP to calculate its checksum and separately commits and verifies the manifest on main. Rerunning an existing version repairs the manifest without replacing the release. If an existing release is missing its ZIP, repair it manually or publish a new version. Branch protection must permit workflow commits. Do not overwrite published versions.

## Install
Add https://raw.githubusercontent.com/mdi/jellyfin-plugin-criterion/main/manifest.json in Jellyfin's Manage Repositories after the first successful workflow. Back up the existing plugin configuration and CSV before upgrading. Install the available version and restart Jellyfin. Verify that the original plugin ID and settings remain, and run the scheduled task. Do not uninstall the working plugin first. If the repository does not recognize the installed plugin, inspect logs before removing anything.

Manual build: ./build.sh. Manual Unraid install: ./install.sh jellyfin. Supply criterion.csv separately if needed. The repository workflow and Jellyfin installation have not been tested here. Review rights to publish artwork and source before making the repository public. No affiliation with Criterion or Jellyfin is implied.

## Collection dashboard (1.2.2)
Run Synchronize Now using saved settings, or use the existing scheduled task. Refresh report displays the latest successful scan including after restart. Reports are stored as criterion-report.json in the Jellyfin data directory, separate from XML settings. Catalog counts are unique normalized title/year keys, not library copies. Unmatched means no match under the configured matching rules, not necessarily absent from disk. CSV export includes all current filter and search results, not just the visible page. The report table supports sorting and 25, 50 or 100 rows per page. Dry runs also produce reports without changing the collection. Existing synchronization remains additive. Automatic catalog retrieval is not included.

### Catalog uploads (1.3.1)
The remote downloader and its scheduled task are removed. Choose a local UTF-8 CSV in plugin settings and click Upload CSV. Administrator authorization is required. The saved CSV path is used; blank years are allowed for box sets, and title/year columns are required. Uploads are limited to 5 MB and reject empty catalogs or removal of more than 5% of existing title/year keys. The old CSV is backed up as .bak before atomic replacement. Optional synchronization uses saved settings; dry run affects synchronization only. No catalog data is published to GitHub. The dashboard report reflects the last completed synchronization.

### v1.3.2
Report refresh bypasses cached responses and displays loading, success, or error feedback without running synchronization.

### v1.5.0
Optional strict synchronization removes unmatched movie memberships only. Enable dry run first, save settings, synchronize and review proposed removals. Disable dry run and save to apply. Non-movie members are preserved. Zero matches, incomplete enumeration and a catalog count drop exceeding 5% from the previous report block strict runs. Existing reports remain readable.

## Matching overrides and provider IDs

Add optional `imdb_id` and `tmdb_id` columns to the CSV (IMDb tt identifier, TMDB numeric identifier). Existing CSV files work unchanged. Matching prioritizes a valid manual override, then a unique provider ID match, then existing title/year matching. Conflicting provider matches stop synchronization. In Configuration, enter one override per line as `Jellyfin movie ID | catalog year | catalog title`. Obtain the movie ID from its Jellyfin details URL. An override whose catalog entry disappears no longer applies. Test strict synchronization in dry-run mode first.
