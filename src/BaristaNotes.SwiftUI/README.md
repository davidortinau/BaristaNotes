# BaristaNotes SwiftUI Next fit spike

This is a separate native iOS head, not a MAUI port. It uses
`Microsoft.SwiftUI.Next` and `Microsoft.SwiftUI.Next.Map` `0.2.0-next.20261208.44`
(MapKit views are in the separate Map package) and references
`BaristaNotes.Core` without changes.

## Run

The project-level `NuGet.Config` points to `lib/swiftui-next` at the repository
root. `.gitignore` excludes `*.nupkg`, so copy these packages into that folder
before restore, or change only this project's feed path:

- `Microsoft.SwiftUI.Next.0.2.0-next.20261208.44.nupkg` (SHA-256
  `9725969ce999e5fe2a406d3fec92a169fccaf027159ab53963d89d29c7117377`)
- `Microsoft.SwiftUI.Next.Map.0.2.0-next.20261208.44.nupkg` (SHA-256
  `57bc0688feb0debc173333f00fe809a00a4c586bed9b47f69a4a9fa8ae568017`)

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

Status: NativeAOT ready (compile only). The app runs on CoreCLR. Do not install
the NativeAOT build.

Package `.44` (core and `Microsoft.SwiftUI.Next.Map`) has `ios-arm64`, `ios-arm64-simulator`, and `macos` slices. The
unsigned device publish compiles:

```sh
dotnet publish src/BaristaNotes.SwiftUI/BaristaNotes.SwiftUI.csproj \
  -c Release -r ios-arm64 -p:PublishAot=true \
  -p:PublishAotUsingRuntimePack=true -p:TrimmerSingleWarn=false \
  -p:EnableCodeSigning=false -p:BuildIpa=false
```

The output is `bin/Release/net11.0-ios/ios-arm64/BaristaNotes.SwiftUI.app`
(arm64 native binary, no managed assemblies). The publish emits 613 unique
IL/AOT warnings: 0 from `Microsoft.SwiftUI.Next` (core and Map), 0 from app
code, and 613 from dependencies (EF Core 603, Microsoft.Maui.Essentials.AI 10).
By code: IL3050 277, IL2060 93, IL2026 71, IL2072 67, IL2075 19, IL2067 18,
IL2111 12, IL2076 9, IL2091 6, IL2087 5, IL3051 5, IL2062 4, IL2070 4,
IL2090 4, IL2046 3, IL2081 3, IL2055 2, IL2069 2, IL2071 2, IL2074 2, IL2092 2,
IL3002 2, IL2093 1 (measured at `2123ad4`). No warnings are suppressed.
The EF Core warnings are future work.

The Apple SDK `27.2.11039` does not permit `dotnet publish` for simulator RIDs.

## Beans, origin map, and filter journey

The app root is one stable `VStack` with `.Tint` and `.PreferredColorScheme`
(`AppRoot.cs`). Toasts are the app-owned `AppToast` (`AppToast.cs`), made from
plain Next primitives.
`BeansScreen.cs` shows:

- A MapKit `Map` with one pin for each bean origin. Tap a pin to filter the
  list. Tap the pin again, or tap "Clear filter", to show all beans.
- The bean list. Tap a bean to open the detail form. Edit the name, roaster,
  origin, or notes, then tap "Save bean".

The screen uses the existing `IBeanService` and the same SQLite database as
the shot log. Accessibility identifiers: `beans.map`, `beans.filter`,
`beans.filter.clear`, `beans.add`, `bean.{id}`, `bean.name`, `bean.roaster`,
`bean.origin`, `bean.notes`, and `bean.save`.

## Package .44 navigation and map

- The beans list and the bean detail are in one `NavigationStack`
  (`AppRoot.BeansStack()`). The detail is pushed.
- As in the released app (`Shell.NavBarIsVisible=false`), both pages hide the
  system navigation bar with
  `.ToolbarVisibility(Visibility.Hidden, ToolbarPlacement.NavigationBar)`, the
  equivalent of `.toolbar(.hidden, for: .navigationBar)`. The detail keeps its
  header tile, and its CANCEL, DELETE, and SAVE tiles pop it.
- Put modifiers on the component body root, not on a `ComponentHost`. A
  modifier on a host logs `NEXT_MODIFIER_ERROR ... Unsupported`.
- The map uses `Position="automatic"` with `PositionChanged`. An origin filter
  refits the map to the filtered pins. The earlier `ResetToken` workaround is
  removed.
- Known gap: if the detail pops while the keyboard is open, the map pins on the
  list move up by about 130-145 pt. The map tiles stay correct. Leave the page
  and come back to rebuild the map. `IgnoresSafeArea(.keyboard)` and a map pan
  do not fix it. `TextEditor.Focused` has no change callback, so the app cannot
  close the keyboard before the pop.
