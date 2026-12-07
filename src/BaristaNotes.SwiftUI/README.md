# BaristaNotes SwiftUI Next fit spike

This is a separate native iOS head, not a MAUI port. It uses
`Microsoft.SwiftUI.Next` `0.2.0-next.20261207.36` and references
`BaristaNotes.Core` without changes.

## Run

The project-level `NuGet.Config` points to the evaluation's local package feed.
Keep that feed available, or change only this project's feed path.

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
