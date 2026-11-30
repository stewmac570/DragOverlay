# Settings and Logger WiFi: mock-up notes

Companion to `parts/settings.html`. One line per control or text found in the
C# and where it appears in the mock-up.

## Checklist: SettingsForm.cs

- Window title "Settings" -> header band title and title bar, both states.
- "Default open folders" section label -> card heading "Default open folders".
- "Castle log folder" + text box + Browse -> folders card, row 1. Drawn with an example path.
- "GPS log folder" + text box + Browse -> folders card, row 2 (code labels the RaceBox folder "GPS log folder").
- "Tune folder" + text box + Browse -> folders card, row 3.
- "Data log folder" + text box + Browse -> folders card, row 4.
- "Car" section label -> card heading "Car".
- "Front wheel diameter (mm)" + text box -> car card, row 1.
- "Rear wheel diameter (mm)" + text box -> car card, row 2.
- "Pinion (teeth)" + text box -> car card, row 3.
- "Spur (teeth)" + text box -> car card, row 4.
- "Transmission ratio" + text box -> car card, row 5.
- "FDR" label (worked out live) -> car card, row 6, as a read-only field. The code's em-dash placeholder was left blank, per the design rule "leave a blank part out".
- "Smooth voltage trace" check box -> voltage smoothing card, both states (off in state 1, on in state 2).
- "Window:" label + numeric up/down, odd 3 to 15 -> the "Window" field beside the check box, with the hint "An odd number from 3 to 15."
- "Logger WiFi..." button -> footer, left.
- "OK" button -> footer, gold primary.
- "Cancel" button -> footer, before OK.
- "Browse..." button -> one per folder row.
- Validation messages (5: front, rear, pinion, spur, ratio) -> not drawn as separate windows; they are warning message boxes and would use the same notice pattern as the Logger WiFi notices. Noted rather than drawn, since the brief asked for the Logger WiFi messages only.
- "Saved for you only, in ..." -> footer spacer, written as the real path `%AppData%\Roaming\DragOverlay`.

## Checklist: LoggerWifiForm.cs

- Window title "Logger WiFi" -> header band title and title bar.
- Status label -> the first card in the body; text changes per state. See states below.
- "Saved on the logger" section -> card heading.
- Network list box -> list inside a flat panel, right of the heading.
- "Remove" button -> right of the list.
- "Add a network (2.4 GHz: house WiFi or phone hotspot)" -> heading "Add a network" with the hint "2.4 GHz only: house WiFi or a phone hotspot." The parenthetical became a hint line.
- "Name" field -> Name box in the Add a network card.
- "Password" field (masked) -> Password box beside Name, drawn as a password field.
- "Add" button -> right of the Password box.
- "Firmware update password (6 or more characters)" -> heading "Firmware update password" with the hint "Six or more characters."
- "Password" field (masked) -> Password box in that card.
- "Save" button -> right of that Password box.
- "The logger turns its WiFi on 15 s after the throttle stops at neutral, and off the moment it moves." -> the note line at the bottom of the body, kept word for word.
- "Refresh" button -> footer, left.
- "Close" button -> footer, right, gold (the window's only gold button).
- "No networks loaded yet" -> added empty-list line for the not-connected states, per the design rule that an empty list says why. Not a code string.

## States drawn

1. Settings, as it opens (smoothing off, window 5).
2. Settings, Smooth voltage trace on (window 7).
3. Logger WiFi, connecting ("Looking for the Big logger on USB, then on WiFi...", controls off, Refresh off).
4. Logger WiFi, not connected ("No Big logger found...", controls off, Refresh on).
5. Logger WiFi, connected ("Big logger over WiFi at 192.168.0.50." plus "WiFi on Home WiFi, 192.168.0.50", list of three saved networks).
6. Logger WiFi, failed ("Lost the logger" red banner).
7. Notice: "Type the network name."
8. Notice: "Pick a network in the list."
9. Notice: "Could not add the network" (the logger's ERROR reply, reworded, amber warning).

## Renames and wording changes

- "FDR" em-dash placeholder -> blank.
- "Add a network (2.4 GHz: ...)" -> "Add a network" with a hint line.
- "Firmware update password (6 or more characters)" -> "Firmware update password" with the hint "Six or more characters."
- Logger error reply "ERROR: the name can't contain | or a line break." -> notice titled "Could not add the network" with the reason in the body, so no internal "ERROR:" wording shows on screen.

## Unsure of

- Folder paths are empty in `Config.cs`; I drew example paths so the picture reads as a real, in-use screen. On a clean profile these four boxes would be blank.
- The C# keeps the Window field always editable even when Smooth voltage trace is off; I left it editable in both states and only differ the tick and value. No option in the current code truly reveals extra fields, so state 2 is the smoothing toggle switched on.
- No light/dark or follow-Windows setting is drawn because the C# has none (the app is dark-only, light theme out of scope in the UI spec).
- The Settings validation message boxes (positive number / whole number) are listed but not drawn; they would use the same notice pattern as the Logger WiFi notices.

## Round 2 (30 November 2026)

- Logger WiFi moved onto the Settings window. The separate Logger WiFi
  window and its "Logger WiFi…" button are gone.
- Each saved network shows its name and password, with Show/Hide and Remove,
  and can be edited in place. The firmware update password shows the same way.
- Showing saved WiFi passwords needs the Big logger firmware to send them
  back. Today `wifi list` returns names only, so rc-logger-wifi needs a new
  read-back command. The app already keeps the firmware update password in
  `ota.txt`, so that one can show without a firmware change.
