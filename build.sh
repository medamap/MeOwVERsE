#!/bin/sh
# Build the solution from any working directory; forward additional MSBuild options.
set -eu
source_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
exec dotnet build "$source_dir/MeOwVERsE.sln" --configuration Release "$@"
