#!/usr/bin/env bash
# Builds the images for each .NET from the packages in artifacts/packages, and runs a release's checks on them.
#   scripts/try-images.sh VERSION
set -euo pipefail

version=$1
for dotnet in 11.0 10.0; do
    for image in lispish lispish-web; do
        docker buildx build --load -f "docker/$image.Dockerfile" --build-arg VERSION="$version" \
            --build-arg DOTNET="$dotnet" -t "try-net$dotnet/$image" artifacts/packages
    done
    "$(dirname "$0")/smoke-release.sh" "$version" images "try-net$dotnet"
done
