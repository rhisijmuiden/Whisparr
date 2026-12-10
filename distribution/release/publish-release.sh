#!/usr/bin/env bash
#
# Builds Whisparr packages and publishes them as a GitHub release of this fork, so the
# built-in updater (Info screen and System > Updates) can find and install them.
# This is the release path while GitHub Actions is unavailable on the fork.
#
#   distribution/release/publish-release.sh --version 2.3.0.4 --channel production
#   distribution/release/publish-release.sh --version 2.3.0.5 --channel test --runtimes "win-x64 linux-x64"
#   distribution/release/publish-release.sh --version 2.3.0.4 --build-only
#
# Channels: production -> full release (branch v2), test -> pre-release (branch v2-develop).
# Requires: dotnet SDK 10, node + yarn, zip, tar, and the gh CLI logged in (unless --build-only).
# Optional: makensis plus distribution/windows/setup/whisparr.nsi to attach a Windows installer.

set -euo pipefail

REPO="${WHISPARR_RELEASE_REPO:-rhisijmuiden/Whisparr}"
FRAMEWORK="net10.0"
VERSION=""
CHANNEL="production"
RUNTIMES="win-x64 linux-x64 linux-musl-x64 linux-arm64 osx-x64 osx-arm64"
BUILD_ONLY="no"
SKIP_BUILD="no"
NOTES_FILE=""

usage() {
    sed -n '2,15p' "$0" | sed 's/^# \{0,1\}//'
    exit 1
}

while [[ $# -gt 0 ]]; do
    case "$1" in
        --version) VERSION="$2"; shift 2 ;;
        --channel) CHANNEL="$2"; shift 2 ;;
        --runtimes) RUNTIMES="$2"; shift 2 ;;
        --repo) REPO="$2"; shift 2 ;;
        --notes) NOTES_FILE="$2"; shift 2 ;;
        --build-only) BUILD_ONLY="yes"; shift ;;
        --skip-build) SKIP_BUILD="yes"; shift ;;
        -h|--help) usage ;;
        *) echo "Unknown option: $1"; usage ;;
    esac
done

if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "--version must look like 2.3.0.4"
    exit 1
fi

case "$CHANNEL" in
    production) BRANCH="v2"; PRERELEASE="" ;;
    test) BRANCH="v2-develop"; PRERELEASE="--prerelease" ;;
    *) echo "--channel must be production or test"; exit 1 ;;
esac

ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$ROOT"

TAG="v$VERSION"
OUT="_artifacts/release-$VERSION"
PROPS="src/Directory.Build.props"
PLIST="distribution/macOS/Whisparr.app/Contents/Info.plist"

if [[ "$BUILD_ONLY" == "no" ]]; then
    command -v gh >/dev/null || { echo "gh CLI is required to publish (or use --build-only)"; exit 1; }

    if gh release view "$TAG" --repo "$REPO" >/dev/null 2>&1; then
        echo "Release $TAG already exists on $REPO"
        exit 1
    fi
fi

restore_version_files() {
    git checkout -- "$PROPS" "$PLIST" 2>/dev/null || true
}

stamp_version() {
    # Same edits as build.sh UpdateVersionNumber: version plus the branch that decides
    # the default update channel of the installed build.
    trap restore_version_files EXIT
    sed -i'' -e "s/<AssemblyVersion>[0-9.*]\+<\/AssemblyVersion>/<AssemblyVersion>$VERSION<\/AssemblyVersion>/g" "$PROPS"
    sed -i'' -e "s/<AssemblyConfiguration>[\$()A-Za-z-]\+<\/AssemblyConfiguration>/<AssemblyConfiguration>$BRANCH<\/AssemblyConfiguration>/g" "$PROPS"
    sed -i'' -e "s/<string>10.0.0.0<\/string>/<string>$VERSION<\/string>/g" "$PLIST"
}

build() {
    local posix_rids=()
    local windows_rids=()

    for rid in $RUNTIMES; do
        if [[ "$rid" == win-* ]]; then windows_rids+=("$rid"); else posix_rids+=("$rid"); fi
    done

    stamp_version
    rm -rf _output

    if [[ ${#posix_rids[@]} -gt 0 ]]; then
        local list
        list="$(IFS=';'; echo "${posix_rids[*]}")"
        echo "Publishing backend for $list"
        dotnet msbuild -restore src/Whisparr.sln -p:SelfContained=True -p:Configuration=Release \
            -p:Platform=Posix "-p:RuntimeIdentifiers=$list" -t:PublishAllRids -v:m -nologo
    fi

    if [[ ${#windows_rids[@]} -gt 0 ]]; then
        local list
        list="$(IFS=';'; echo "${windows_rids[*]}")"
        echo "Publishing backend for $list"
        dotnet msbuild -restore src/Whisparr.sln -p:SelfContained=True -p:Configuration=Release \
            -p:Platform=Windows -p:EnableWindowsTargeting=true "-p:RuntimeIdentifiers=$list" -t:PublishAllRids -v:m -nologo
    fi

    echo "Building UI"
    yarn install --frozen-lockfile --network-timeout 120000
    yarn run build --env production

    for rid in $RUNTIMES; do
        WHISPARRVERSION="$VERSION" BUILD_SOURCEBRANCHNAME="$BRANCH" ./build.sh --packages -r "$rid" -f "$FRAMEWORK"
    done

    restore_version_files
}

package() {
    rm -rf "$OUT"
    mkdir -p "$OUT"

    for rid in $RUNTIMES; do
        local folder="_artifacts/$rid/$FRAMEWORK"
        local name="Whisparr.$VERSION.$rid"

        [[ -d "$folder/Whisparr" ]] || { echo "Missing $folder/Whisparr, build first"; exit 1; }

        find "$folder/Whisparr" \( -name Whisparr -o -name Whisparr.Update -o -name ffprobe \) -type f -exec chmod a+x {} \;

        if [[ "$rid" == win-* ]]; then
            (cd "$folder" && rm -f "$ROOT/$OUT/$name.zip" && zip -rq "$ROOT/$OUT/$name.zip" ./Whisparr)
        else
            tar -zcf "$OUT/$name.tar.gz" -C "$folder" Whisparr
        fi
    done

    if [[ " $RUNTIMES " == *" win-x64 "* ]] && command -v makensis >/dev/null && [[ -f distribution/windows/setup/whisparr.nsi ]]; then
        echo "Building Windows installer"
        makensis -V2 -DVERSION="$VERSION" -DRUNTIME=win-x64 \
            -DSOURCE="$ROOT/_artifacts/win-x64/$FRAMEWORK/Whisparr" \
            -DOUTFILE="$ROOT/$OUT/Whisparr.$VERSION.win-x64-installer.exe" \
            -DICON="$ROOT/distribution/windows/setup/inno/Whisparr.ico" \
            distribution/windows/setup/whisparr.nsi || echo "Installer build failed, continuing without it"
    fi

    (cd "$OUT" && sha256sum ./* > SHA256SUMS.txt)
    echo "Packages in $OUT:"
    ls -la "$OUT"
}

release_notes() {
    local notes="$OUT/notes.md"

    if [[ -n "$NOTES_FILE" ]]; then
        cp "$NOTES_FILE" "$notes"
    else
        local previous
        previous="$(git describe --tags --abbrev=0 --match 'v*' 2>/dev/null || true)"
        {
            echo "## What's Changed"
            if [[ -n "$previous" ]]; then
                git log "$previous..HEAD" --no-merges --pretty=format:"- %s (%h)"
            else
                git log -20 --no-merges --pretty=format:"- %s (%h)"
            fi
            echo
        } > "$notes"
    fi

    echo "$notes"
}

if [[ "$SKIP_BUILD" == "no" ]]; then
    build
fi

package

if [[ "$BUILD_ONLY" == "yes" ]]; then
    echo "Build only: nothing published."
    exit 0
fi

NOTES="$(release_notes)"
COMMIT="$(git rev-parse HEAD)"

echo "Publishing $TAG ($CHANNEL) to $REPO"
gh release create "$TAG" --repo "$REPO" --target "$COMMIT" --title "$VERSION" \
    --notes-file "$NOTES" $PRERELEASE \
    "$OUT"/Whisparr.* "$OUT/SHA256SUMS.txt"

echo "Published https://github.com/$REPO/releases/tag/$TAG"
