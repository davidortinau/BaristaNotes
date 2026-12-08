# BaristaNotes SwiftUI Next fit spike

This is a separate native iOS head, not a MAUI port. It uses
`Microsoft.SwiftUI.Next` `0.2.0-next.20261207.38` and references
`BaristaNotes.Core` without changes.

## Run

The project-level `NuGet.Config` points to `lib/swiftui-next` at the repository
root. `.gitignore` excludes `*.nupkg`, so copy
`Microsoft.SwiftUI.Next.0.2.0-next.20261207.38.nupkg` (SHA-256
`e407578e4cd378bd1ccaeef2690d34d0ee72811ca09ab622dc62bf4b5ec4b183`) into that
folder before restore, or change only this project's feed path.

```sh
dotnet build src/BaristaNotes.SwiftUI/BaristaNotes.SwiftUI.csproj \
  -r iossimulator-arm64
xcrun simctl create "BaristaNotes Next Fit" \
  com.apple.CoreSimulator.SimDeviceType.iPhone-17-Pro \
  com.apple.CoreSimulator.SimRuntime.iOS-26-5
```

Use the returned simulator ID to boot the new simulator, install the built
`.app`, and launch `com.baristanotes.swiftui.spike`. Do not erase an existing
simulator or uninstall an existing app.

## Journey

1. Enter a coffee name and select **Add coffee bag**.
2. Select **Add shot**. Enter the recipe and tasting notes.
3. Close the keyboard with Return, or scroll to the actions. Select **Save shot**.
4. Select the saved shot to edit it. Save, or select **Cancel**.
5. Terminate and launch the app. The saved shot remains in the list.

The new bundle has its own SQLite database in its Library directory. All coffee,
bag, and shot writes use the existing core services. The spike does not copy
data from another app sandbox and does not add seed rows.

## Limits

The head shows the latest 100 shots. It has no pagination, delete action,
equipment selection, photo flow, rating editor, or sync. The editor replaces
the form content; it is not a pushed navigation destination. These limits keep
the evaluation to one saved-shot journey. System fonts and native form rows
are used with the existing coffee background and tint palette.

## NativeAOT evaluation

The `.38` Debug build passes. A diagnostic NativeAOT simulator build is:

```sh
dotnet build src/BaristaNotes.SwiftUI/BaristaNotes.SwiftUI.csproj \
  -c Release -r iossimulator-arm64 -p:PublishAot=true \
  -p:PublishAotUsingRuntimePack=true -p:_IsPublishing=true
```

On Apple SDK `27.2.11039`, `_IsPublishing=true` is required for this
diagnostic build to use NativeAOT. Confirm ILC ran and the `.app` has no
managed assemblies. This build does not replace device publish evidence.

The `.38` diagnostic build emits 601 unique IL/AOT warnings: 0 from
`Microsoft.SwiftUI.Next`, 0 from app code, and all others from EF Core and its
dependencies (mostly IL3050 and IL2026). The decision is not to install this
warning-bearing diagnostic build, so the NativeAOT runtime journey is not run.
No warnings are suppressed. `TrimmerSingleWarn=false` expands the
assembly summaries into individual warnings.

Unsigned device publish uses:

```sh
dotnet publish src/BaristaNotes.SwiftUI/BaristaNotes.SwiftUI.csproj \
  -c Release -r ios-arm64 -p:PublishAot=true \
  -p:PublishAotUsingRuntimePack=true \
  -p:EnableCodeSigning=false -p:BuildIpa=false
```

Package `.38` lacks an iOS device framework, so this publish is blocked
before AOT analysis with: `No matching framework found inside
'.../Microsoft.SwiftUI.Next.resources.zip'. SupportedPlatform: 'ios',
SupportedPlatformVariant: '', SupportedArchitectures: 'ARM64'.` The
xcframework contains only `ios-arm64-simulator`. Signed device publishing also needs a provisioning
profile. The Apple SDK does not permit `dotnet publish` for simulator
RIDs; that restriction is not overridden here.
