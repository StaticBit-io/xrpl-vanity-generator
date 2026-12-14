#!/usr/bin/env bash
# Builds the macOS disk image of the desktop application:
#
#   XrplVanity-<version>-macos-universal.dmg
#     XRPL Vanity.app   one universal app (Apple silicon and Intel)
#     Applications      a link to /Applications, to drag the app onto
#
# The DMG and its .sha256 land in the output directory, artifacts/macos by default. The release
# workflow runs this script, so a local run produces the same image. The last line printed on
# stdout is the DMG's path; everything else goes to stderr.
#
# Environment:
#   CODESIGN_IDENTITY        Developer ID Application identity, e.g.
#                            "Developer ID Application: SBP Labs Inc (6HNP4L2QRV)". Unset: an
#                            unsigned build, for trying the script; it cannot be notarized.
#   NOTARY_KEY_PATH          App Store Connect API key (.p8), its key id and its issuer id. All
#   NOTARY_KEY_ID            three set: the DMG is notarized and the ticket stapled. Unset: the
#   NOTARY_ISSUER_ID         DMG is signed only, and Gatekeeper will refuse it on other Macs.
#   VANITY_SKIP_XCODE_CHECK  1: build with an Xcode newer than the maccatalyst workload expects.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
out="${1:-$root/artifacts/macos}"
dotnet="${DOTNET:-dotnet}"

version="$(sed -n 's:.*<VanityVersion>\(.*\)</VanityVersion>.*:\1:p' "$root/Directory.Build.props" | head -1)"
[ -n "$version" ] || { echo "No VanityVersion in Directory.Build.props." >&2; exit 1; }

name="XrplVanity-$version-macos-universal"
dmg="$out/$name.dmg"
staging="$out/staging"
rm -rf "$staging" "$dmg" "$dmg.sha256"
mkdir -p "$staging"

args=(build "$root/src/XrplVanity.App/XrplVanity.App.csproj" -c Release -f net10.0-maccatalyst --nologo)
if [ -n "${CODESIGN_IDENTITY:-}" ]; then
  args+=("-p:CodesignKey=$CODESIGN_IDENTITY")
fi
if [ "${VANITY_SKIP_XCODE_CHECK:-}" = "1" ]; then
  args+=(-p:ValidateXcodeVersion=false)
fi
# DartSassBuilder ships a net8.0 tool; on a machine with only the .NET 10 runtime it must roll forward.
DOTNET_ROLL_FORWARD=LatestMajor "$dotnet" "${args[@]}" >&2

app="$root/src/XrplVanity.App/bin/Release/net10.0-maccatalyst/XRPL Vanity.app"
[ -d "$app" ] || { echo "The build produced no app at $app" >&2; exit 1; }

# Without the stylesheet the application starts and renders unstyled, and nothing else would
# notice; see _IncludeCompiledSass in XrplVanity.App.Core.csproj.
css="$app/Contents/Resources/wwwroot/_content/XrplVanity.App.Core/scss/app.css"
[ -s "$css" ] || { echo "The application has no stylesheet: $css" >&2; exit 1; }

archs="$(lipo -archs "$app/Contents/MacOS/XrplVanity.App")"
for arch in arm64 x86_64; do
  [[ " $archs " == *" $arch "* ]] || { echo "The app is not universal: it holds $archs, not $arch." >&2; exit 1; }
done

ditto "$app" "$staging/XRPL Vanity.app"
ln -s /Applications "$staging/Applications"

if [ -n "${CODESIGN_IDENTITY:-}" ]; then
  codesign --verify --strict --deep "$staging/XRPL Vanity.app" >&2
fi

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

hash="$(shasum -a 256 "$dmg" | cut -d' ' -f1)"
printf '%s *%s' "$hash" "$name.dmg" > "$dmg.sha256"
echo "$(du -h "$dmg" | cut -f1) $dmg" >&2
echo "$dmg"
