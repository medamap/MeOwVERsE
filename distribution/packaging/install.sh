#!/bin/sh
# Install the entire self-contained payload; the launcher keeps its libraries together.
set -eu
package=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
case "$(uname -s)/$(uname -m)" in
    Darwin/arm64) expected=osx-arm64 ;;
    Darwin/x86_64) expected=osx-x64 ;;
    Linux/x86_64) expected=linux-x64 ;;
    Linux/aarch64|Linux/arm64) expected=linux-arm64 ;;
    *) echo 'Unsupported OS/CPU; use the matching release package.' >&2; exit 1 ;;
esac
[ "$(cat "$package/RID")" = "$expected" ] || {
    echo "This machine requires the $expected package." >&2; exit 1;
}
bin="$HOME/.local/bin"
lib="$HOME/.local/lib"
mkdir -p "$bin" "$lib"
stage=$(mktemp -d "$lib/.meowverse-install.XXXXXX")
trap 'rm -rf "$stage"' 0
trap 'exit 1' HUP INT TERM
mkdir "$stage/meowverse"
for entry in cli host skill-pack docs distribution README.md LICENSE RID; do
    cp -R "$package/$entry" "$stage/meowverse/"
done
chmod +x "$stage/meowverse/cli/MeOwVERsE.Cli" "$stage/meowverse/host/MeOwVERsE.Host" "$stage/meowverse/skill-pack/MeOwVERsE.SkillPack"
cat > "$stage/kk" <<'LAUNCHER'
#!/bin/sh
bin=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
exec "$bin/../lib/meowverse/cli/MeOwVERsE.Cli" "$@"
LAUNCHER
chmod +x "$stage/kk"
# Fully stage the copy before replacing an earlier installation.
rm -rf "$lib/meowverse"
mv "$stage/meowverse" "$lib/meowverse"
mv "$stage/kk" "$bin/kk"
if [ -e "$bin/meowverse" ] || [ -L "$bin/meowverse" ]; then
    rm -rf "$bin/meowverse"
    printf 'Removed superseded payload: %s/meowverse\n' "$bin"
fi
printf 'Installed: %s/kk\nPayload: %s/meowverse\nAdd %s to PATH, then run: kk version\n' "$bin" "$lib" "$bin"
