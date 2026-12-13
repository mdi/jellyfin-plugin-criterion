#!/usr/bin/env bash
set -euo pipefail
cd -- "$(dirname -- "$0")"
container=${1:-jellyfin}
[[ -s dist/Jellyfin.Plugin.Criterion.dll ]] || { echo 'Run ./build.sh first'; exit 1; }
# Detect the active layout from the existing plugin/configuration directory.
plugin_dir=$(docker exec "$container" sh -c 'for p in /config/data/plugins /config/plugins; do if [ -f "$p/configurations/Jellyfin.Plugin.Criterion.xml" ]; then echo "$p"; exit; fi; done; for p in /config/data/plugins /config/plugins; do if [ -d "$p/configurations" ]; then echo "$p"; exit; fi; done; exit 1')
config=$(docker inspect "$container" --format '{{range .Mounts}}{{if eq .Destination "/config"}}{{.Source}}{{end}}{{end}}')
[[ -n "$config" && -d "$config" ]] || { echo 'Cannot locate host /config mount'; exit 1; }
root="$config/${plugin_dir#/config/}"
[[ -d "$root" ]] || exit 1
new="$root/Criterion Collection_1.1.1.0"
backup="$config/criterion-plugin-backup-$(date +%Y%m%d-%H%M%S)"
[[ ! -e "$new" ]] || { echo 'Version 1.1.1.0 already exists; aborting'; exit 1; }
[[ -f "$config/criterion.csv" || -f criterion.csv ]] || { echo "Supply criterion.csv before installing"; exit 1; }
mkdir -p "$backup"
docker stop "$container"
trap 'echo "Installation interrupted; backup: $backup. Inspect before restarting."' ERR
mkdir -p "$new"
install -m 644 dist/Jellyfin.Plugin.Criterion.dll "$new/"
install -m 644 meta.json "$new/"
install -m 644 thumb.png "$new/"
for old in "$root"/Criterion\ Collection_*; do
  [[ "$old" == "$new" || ! -d "$old" ]] && continue
  mv -- "$old" "$backup/"
done
if [[ -f "$root/configurations/Jellyfin.Plugin.Criterion.xml" ]]; then cp -p "$root/configurations/Jellyfin.Plugin.Criterion.xml" "$backup/"; fi
if [[ ! -e "$config/criterion.csv" ]]; then install -m 644 criterion.csv "$config/criterion.csv"; fi
chown -R --reference="$root/configurations" "$new"
chmod -R u+rwX,g+rwX "$new"
if [[ -f "$config/criterion.csv" ]]; then chmod a+r "$config/criterion.csv"; fi
docker start "$container"
echo "Installed in $new; backup: $backup"
