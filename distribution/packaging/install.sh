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
mkdir -p "$bin"
stage=$(mktemp -d "$bin/.meowverse-install.XXXXXX")
trap 'rm -rf "$stage"' EXIT
trap 'exit 1' HUP INT TERM
for entry in cli host skill-pack docs distribution README.md LICENSE RID; do
    cp -R "$package/$entry" "$stage/"
done
chmod +x "$stage/cli/MeOwVERsE.Cli" "$stage/host/MeOwVERsE.Host" "$stage/skill-pack/MeOwVERsE.SkillPack"
cat > "$stage/kk" <<'LAUNCHER'
#!/bin/sh
bin=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
exec "$bin/meowverse/cli/MeOwVERsE.Cli" "$@"
LAUNCHER
chmod +x "$stage/kk"
# Fully stage the copy before replacing an earlier installation.
rm -rf "$bin/meowverse"
mkdir -p "$bin/meowverse"
for entry in cli host skill-pack docs distribution README.md LICENSE RID; do
    mv "$stage/$entry" "$bin/meowverse/"
done
mv "$stage/kk" "$bin/kk"
printf 'Installed: %s/kk\nAdd %s to PATH, then run: kk version\n' "$bin" "$bin"
