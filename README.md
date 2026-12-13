# Criterion Collection for Jellyfin

Based on the tested v1.0.3 plugin; targets Jellyfin 12.4 / .NET 10. Synchronizes a local CSV (title, year columns) into The Criterion Collection, additively. Existing CSV and XML are not bundled in release packages. Keep /config/criterion.csv on your server. New installations default to dry run.

## Publish
Create an empty public GitHub repository named jellyfin-plugin-criterion, push this directory to main, then run Actions > Build and publish plugin > Run workflow. Enable read/write workflow permissions if required. The workflow creates a release and commits the manifest with its actual ZIP checksum. The initial empty manifest is intentional. If release creation succeeds but manifest publication fails, inspect the workflow and repair the manifest or delete the failed release/tag before retrying. Do not overwrite published versions. For future releases increment the project and meta.json versions together. Branch protection must permit the workflow to update main.

## Install
Add https://raw.githubusercontent.com/mdi/jellyfin-plugin-criterion/main/manifest.json in Jellyfin's Manage Repositories after the first successful workflow. Back up the existing plugin configuration and CSV before upgrading. Install the available version and restart Jellyfin. Verify that the original plugin ID and settings remain, and run the scheduled task. Do not uninstall the working plugin first. If the repository does not recognize the installed plugin, inspect logs before removing anything.

Manual build: ./build.sh. Manual Unraid install: ./install.sh jellyfin. Supply criterion.csv separately if needed. The repository workflow and Jellyfin installation have not been tested here. Review rights to publish artwork and source before making the repository public. No affiliation with Criterion or Jellyfin is implied.
