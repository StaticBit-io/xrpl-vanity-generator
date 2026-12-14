#!/usr/bin/env bash
# Builds the macOS disk image of the desktop application:
#
#   XrplVanity-<version>-macos-universal.dmg
#     XRPL Vanity.app   one universal app (Apple silicon and Intel)
#     Applications      a link to /Applications, to drag the app onto
#
#   app/build-macos.sh build   [out]   compile the unsigned app into <out>/XRPL Vanity.app
#   app/build-macos.sh package [out]   sign that app, wrap it in the DMG, sign, notarize, staple
#   app/build-macos.sh         [out]   both
#
# The two halves are separate so that the release workflow compiles with no secret in reach: the
# build runs third-party MSBuild targets and tools from NuGet, and none of them should ever see an
# unlocked signing keychain or the notarization key. The DMG and its .sha256 land in <out>,
# artifacts/macos by default. The last line on stdout is the DMG's path; the rest goes to stderr.
#
# Environment (package only):
#   CODESIGN_IDENTITY        "Developer ID Application: SBP Labs Inc (6HNP4L2QRV)". Unset: an
#                            unsigned DMG, for trying the script; it cannot be notarized.
#   NOTARY_KEY_PATH          App Store Connect API key (.p8), its key id and its issuer id. All
#   NOTARY_KEY_ID            three set: the DMG is notarized and the ticket stapled. Unset: signed
#   NOTARY_ISSUER_ID         only, and Gatekeeper refuses it on other Macs.
# Environment (build only):
#   VANITY_SKIP_XCODE_CHECK  1: build with an Xcode newer than the maccatalyst workload expects.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
phase="all"
case "${1:-}" in build|package) phase="$1"; shift ;; esac
out="${1:-$root/artifacts/macos}"
mkdir -p "$out"
out="$(cd "$out" && pwd)"
dotnet="${DOTNET:-dotnet}"
app="$out/XRPL Vanity.app"
entitlements="$root/src/XrplVanity.App/Platforms/MacCatalyst/Entitlements.plist"

version="$(sed -n 's:.*<VanityVersion>\(.*\)</VanityVersion>.*:\1:p' "$root/Directory.Build.props" | head -1)"
[ -n "$version" ] || { echo "No VanityVersion in Directory.Build.props." >&2; exit 1; }
name="XrplVanity-$version-macos-universal"
dmg="$out/$name.dmg"

build() {
  rm -rf "$app"
  local args=(build "$root/src/XrplVanity.App/XrplVanity.App.csproj" -c Release -f net10.0-maccatalyst --nologo)
  if [ "${VANITY_SKIP_XCODE_CHECK:-}" = "1" ]; then
    args+=(-p:ValidateXcodeVersion=false)
  fi
  # DartSassBuilder ships a net8.0 tool; with only the .NET 10 runtime it must roll forward.
  DOTNET_ROLL_FORWARD=LatestMajor "$dotnet" "${args[@]}" >&2

  local built="$root/src/XrplVanity.App/bin/Release/net10.0-maccatalyst/XRPL Vanity.app"
  [ -d "$built" ] || { echo "The build produced no app at $built" >&2; exit 1; }

  # Without the stylesheet the application starts and renders unstyled, and nothing else would
  # notice; see _IncludeCompiledSass in XrplVanity.App.Core.csproj.
  local css="$built/Contents/Resources/wwwroot/_content/XrplVanity.App.Core/scss/app.css"
  [ -s "$css" ] || { echo "The application has no stylesheet: $css" >&2; exit 1; }

  local archs
  archs="$(lipo -archs "$built/Contents/MacOS/XrplVanity.App")"
  for arch in arm64 x86_64; do
    [[ " $archs " == *" $arch "* ]] || { echo "The app is not universal: it holds $archs, not $arch." >&2; exit 1; }
  done

  ditto "$built" "$app"
}

package() {
  [ -d "$app" ] || { echo "No app to package at $app; run '$0 build' first." >&2; exit 1; }
  rm -f "$dmg" "$dmg.sha256"

  if [ -n "${CODESIGN_IDENTITY:-}" ]; then
    # Inside out: every nested library and framework first, then the app with its entitlements.
    # All of it under the hardened runtime and with a secure timestamp, which notarization requires.
    while IFS= read -r -d '' nested; do
      codesign --force --sign "$CODESIGN_IDENTITY" --timestamp --options runtime "$nested" >&2
    done < <(find "$app/Contents" \( -name '*.dylib' -o -name '*.framework' -o -name '*.so' \) -print0 | sort -rz)
    codesign --force --sign "$CODESIGN_IDENTITY" --timestamp --options runtime \
      --entitlements "$entitlements" "$app" >&2
    codesign --verify --strict --deep "$app" >&2
  fi

  local staging="$out/staging"
  rm -rf "$staging"
  mkdir -p "$staging"
  ditto "$app" "$staging/XRPL Vanity.app"
  ln -s /Applications "$staging/Applications"
  hdiutil create -volname "XRPL Vanity" -srcfolder "$staging" -fs HFS+ -format UDZO -ov "$dmg" >&2
  rm -rf "$staging"

  if [ -n "${CODESIGN_IDENTITY:-}" ]; then
    codesign --sign "$CODESIGN_IDENTITY" --timestamp "$dmg" >&2
    if [ -n "${NOTARY_KEY_PATH:-}" ] && [ -n "${NOTARY_KEY_ID:-}" ] && [ -n "${NOTARY_ISSUER_ID:-}" ]; then
      # --wait returns once Apple has an answer; a rejection exits non-zero and prints the log id.
      xcrun notarytool submit "$dmg" --key "$NOTARY_KEY_PATH" --key-id "$NOTARY_KEY_ID" \
        --issuer "$NOTARY_ISSUER_ID" --wait >&2
      xcrun stapler staple "$dmg" >&2
      spctl --assess --type open --context context:primary-signature -v "$dmg" >&2
    else
      echo "Not notarized: NOTARY_KEY_PATH, NOTARY_KEY_ID and NOTARY_ISSUER_ID are not all set." >&2
    fi
  fi

  local hash
  hash="$(shasum -a 256 "$dmg" | cut -d' ' -f1)"
  printf '%s *%s' "$hash" "$name.dmg" > "$dmg.sha256"
  echo "$(du -h "$dmg" | cut -f1) $dmg" >&2
  echo "$dmg"
}

case "$phase" in
  build) build ;;
  package) package ;;
  all) build; package ;;
esac
