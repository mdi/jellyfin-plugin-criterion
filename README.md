# Criterion Collection for Jellyfin

Based on the tested v1.0.3 plugin; targets Jellyfin 12.4 / .NET 10. Synchronizes a local CSV (title, year columns) into The Criterion Collection, additively. Existing CSV and XML are not bundled in release packages. Keep /config/criterion.csv on your server. New installations default to dry run.

## Publish
Pull the latest main before changing versions. Preserve the existing manifest.json. Increment Criterion.csproj and meta.json together, push to main, then run Actions > Build and publish plugin. The workflow downloads the published ZIP to calculate its checksum and separately commits and verifies the manifest on main. Rerunning an existing version repairs the manifest without replacing the release. If an existing release is missing its ZIP, repair it manually or publish a new version. Branch protection must permit workflow commits. Do not overwrite published versions.

## Install
Add https://raw.githubusercontent.com/mdi/jellyfin-plugin-criterion/main/manifest.json in Jellyfin's Manage Repositories after the first successful workflow. Back up the existing plugin configuration and CSV before upgrading. Install the available version and restart Jellyfin. Verify that the original plugin ID and settings remain, and run the scheduled task. Do not uninstall the working plugin first. If the repository does not recognize the installed plugin, inspect logs before removing anything.

Manual build: ./build.sh. Manual Unraid install: ./install.sh jellyfin. Supply criterion.csv separately if needed. The repository workflow and Jellyfin installation have not been tested here. Review rights to publish artwork and source before making the repository public. No affiliation with Criterion or Jellyfin is implied.

## Collection dashboard (1.2.2)
Run Synchronize Now using saved settings, or use the existing scheduled task. Refresh report displays the latest successful scan including after restart. Reports are stored as criterion-report.json in the Jellyfin data directory, separate from XML settings. Catalog counts are unique normalized title/year keys, not library copies. Unmatched means no match under the configured matching rules, not necessarily absent from disk. CSV export includes all current filter and search results, not just the visible page. The report table supports sorting and 25, 50 or 100 rows per page. Dry runs also produce reports without changing the collection. Existing synchronization remains additive. Automatic catalog retrieval is not included.

### Catalog updates (1.3.0)
The Update Criterion Catalog task has no default triggers. Run manually first; add a weekly trigger in Jellyfin Scheduled Tasks only after verifying the result. The experimental HTML importer accepts only the official unfiltered list URL, requires the advertised row count and rejects large changes. Existing CSV is required and backed up as `.bak` before replacement. If the site paginates or changes markup, the update fails safely; use manual CSV in that case. The optional follow-up synchronization is queued using saved settings. Dry run applies to collection synchronization, not CSV replacement. Catalog results are persisted separately from film reports.
