#!/bin/sh
# Build and package from any working directory. No publishing to external services.
set -eu
source_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
if [ "${1-}" = --help ]; then
    echo "Usage: $0 [--build-only] [dotnet build options ...]"
    echo 'Default: Release build + five self-contained RID zip files and SHA256SUMS.'
    echo 'Output: artifacts/releases (replaced only after successful packaging).'
    exit 0
fi
if [ "${1-}" = --build-only ]; then
    shift
    exec dotnet build "$source_dir/MeOwVERsE.sln" --configuration Release "$@"
fi
for tool in dotnet git tar zip shasum; do
    command -v "$tool" >/dev/null 2>&1 || { echo "Required tool: $tool" >&2; exit 1; }
done
dotnet build "$source_dir/MeOwVERsE.sln" --configuration Release "$@"
mkdir -p "$source_dir/artifacts"
stage=$(mktemp -d "$source_dir/artifacts/.packaging.XXXXXX")
trap 'rm -rf "$stage"' EXIT
trap 'exit 1' HUP INT TERM
mkdir -p "$stage/releases"
# Only tracked release documents: no local DBs, bootstrap reports or bin/obj.
git -C "$source_dir" archive --format=tar --output="$stage/documents.tar" HEAD docs distribution
for rid in osx-arm64 osx-x64 win-x64 linux-x64 linux-arm64; do
    name="MeOwVERsE-$rid"
    package="$stage/$name"
    mkdir -p "$package"
    dotnet publish "$source_dir/src/Cli/MeOwVERsE.Cli.csproj" -c Release -r "$rid" --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishAot=false -o "$package/cli"
    dotnet publish "$source_dir/src/Host/MeOwVERsE.Host.csproj" -c Release -r "$rid" --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishAot=false -o "$package/host"
    dotnet publish "$source_dir/distribution/skill-pack-v1/host/MeOwVERsE.SkillPack.csproj" -c Release -r "$rid" --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -p:PublishAot=false -o "$package/skill-pack"
    tar -xf "$stage/documents.tar" -C "$package"
    cp "$source_dir/README.md" "$source_dir/LICENSE" "$package/"
    cp "$source_dir/distribution/packaging/install.sh" "$source_dir/distribution/packaging/install.ps1" "$package/"
    printf '%s\n' "$rid" > "$package/RID"
    (cd "$stage" && zip -q -r "releases/$name.zip" "$name")
    (cd "$stage/releases" && shasum -a 256 "$name.zip" > "$name.zip.sha256")
    rm -rf "$package"
done
(cd "$stage/releases" && cat ./*.zip.sha256 > SHA256SUMS && shasum -a 256 -c SHA256SUMS)
rm -rf "$source_dir/artifacts/releases"
mv "$stage/releases" "$source_dir/artifacts/releases"
echo "Packages: $source_dir/artifacts/releases"
