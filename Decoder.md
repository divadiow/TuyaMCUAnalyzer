# Working with a capture

Start with generic decoding. Inspect the raw bytes before assigning names or units. A datapoint number only has meaning in the context of its device, type and role. For example, DP2 reports brightness on a Neo dimmer and humidity on a TH06.

## Reading the display

- **Input** separates files, pasted data and UART sessions. For text, use compact or spaced pairs of hex digits. Put `//R` (IN) or `//S` (OUT) on its own line before a block, optionally followed by a time. Unmarked bytes have direction `?`. Use **Open binary** for binary files regardless of extension. The Examples menu detects the bundled binary recordings with .txt names.
- **Decoded rows** show one row per DP, or one per frame without DPs. Frame and DP numbers relate rows to the same packet. Double-click for details. CSV follows the displayed rows and includes the source, time when available, and profile status. Raw copy preserves the original text or represents binary bytes in hex, including noise and partial tails.
- **Tracker** groups by decimal ID, wire type and role. Seen counts observations, VCnt counts distinct byte values and Changes counts transitions between observations. Click a heading to sort. Double-click a tracker entry to jump to the latest matching frame. Use **Follow latest** to resume scrolling.
- **Warnings** keep damaged candidates visible. A failed checksum can overlap a later valid frame. The byte counter counts bytes outside valid frames once. Invalid packets and nonstandard DP values stay out of the tracker. Raw and bitmap values stay hexadecimal. HSV preview is an optional interpretation of 12-character strings.

## Live capture

RX and TX assemble fragments separately. Times are host read times. They cannot establish the exact order of bytes on two wires. Pausing discards incoming data and ends the current session. Closing a port also ends the session and reports discarded queued bytes. The next traffic starts a fresh input. **Clear all** also clears pending bytes.

If pending bytes grow after a corrupt length, **Resync UART** ends the partial data on both channels and searches it for complete frames. Wait if a genuine long frame might still be arriving. Raw replay honours the `//RESYNC` boundary. The reader queue is limited to 1 MiB per port and stops with a warning on overflow. Recordings and displayed rows stay in memory until cleared. Save and clear between long experiments.

## Protocol selection

Auto uses version, command and payload shape. Some command numbers overlap. A question mark flags alternatives. Choose Standard for Wi-Fi MCU captures or Legacy for older low-power modules when the family is known. Unrecognised payloads remain available in hex.

Coverage includes standard DP commands 06, 07 and 22, record reports 34/0B and cache traffic 90. Legacy layouts include 05 reports, 06 local time, 07 Wi-Fi tests, 08 stored reports and acknowledgements, 09 control and 10 cache traffic. A command name alone does not imply payload support.

See Tuya's [Wi-Fi basic features](https://developer.tuya.com/en/docs/mcu-standard-protocol/MCUSDK-wifi-base?id=Kd2bxu84567gk) and [low-power serial protocol](https://developer.tuya.com/en/docs/iot/tuyacloudlowpoweruniversalserialaccessprotocol?id=K95afs9h4tjjh).

## Device profiles

Select a profile manually for the current input. The generic value remains visible alongside any annotation. A readable, checksum-valid command 01 report can confirm the protocol byte, product ID and firmware or block a conflicting selection. Missing or unsupported identity data leaves a manual choice unverified. Only simple flat product objects are recognised. Conflicting identities block annotations. Select **Generic** to remove a profile.

The menu lists XML files in the profiles folder beside the executable. **Rescan profiles** reloads selections and reverts missing or invalid files to generic. Use **Open XML profile** for other files, including the [PR 5](https://github.com/openshwprojects/TuyaMCUAnalyzer/pull/5) RGB example DP-Light.xml. It illustrates DPs 20–24 and has no product restriction.

### Recorded layouts

The table lists the supported subset of each device. The XML files contain the exact observed identities. Links provide device context. See [the sample manifest](tests/Captures.tsv) for file names, identified layouts and DP counts in the repository.

| Profile | Decimal datapoints and limits |
| --- | --- |
| [TH06 WB3S](https://www.elektroda.com/rtvforum/topic3880546.html) | 1 temperature in tenths of °C, 2 whole % humidity. [OpenBeken scales](https://github.com/openshwprojects/OpenBK7231T_App/blob/f1ad8fb84cb40d34bcf7d6dbd58668a925314789/docs/autoexecExamples.md). Negative temperatures are unverified on this device. |
| [Neo NAS-DM01W](https://www.elektroda.com/rtvforum/topic3938163.html) | 1 power, 2 brightness in tenths of a percent. |
| [PJ-MGW1103](https://www.elektroda.com/rtvforum/topic4053493.html) | 18 current in mA, 19 active power in tenths of W, 20 voltage in tenths of V. Single clamp. |
| [USB light sensor](https://www.elektroda.com/rtvforum/topic3984681.html) | 6 light band code, 7 lux, 101 find me. |
| [MD5G20](https://www.elektroda.com/rtvforum/topic3987582.html) | 1 presence enum, 2 sensitivity, 3 and 4 thresholds, 6 self-test code, 9 distance, 101 detection delay in tenths of s, 104 lux. Distance units and polarity omitted. |
| [DS06](https://www.elektroda.com/rtvforum/topic3914412.html) | 1 contact, 3 battery code. Only the e7dny8zvmiyhqerw variant. No polarity or percentage assumed. |
| Hiking DTS238-7 TOMZN 60A | 1 switch, 9 countdown. The timer test shows a countdown from 60. Unit unspecified. |
| [AT4PBW 1.0.5](https://www.elektroda.com/rtvforum/topic3941692.html) | 16 switch, 17 four records displayed as two bytes and a raw 16-bit number each. No trip interpretation. |

Open **on_esp_rx_centerButton.txt** and choose the Neo profile. DP2 contains 00000064 (100 decimal) and displays 10 %. The profile uses this definition.

```xml
<DP id="2" type="2" name="Brightness">
  <Field name="value" bytes="4" scale="0.1" unit=" %" />
</DP>
```

### XML version 1

Use a Profile root with name and version="1". To restrict a layout, supply pid, firmware and protocol together. DP uses decimal id and type. Command uses decimal version and id. Unknown attributes are errors.

Fields consume 1–4 big-endian bytes or 1–8 ASCII hex digits with asciiHex="true". Use signed="true" for binary two's complement before scaling. Named Enum tables map unsigned codes. A final Repeat consumes complete blocks or enforces an explicit count. See the AT4PBW example. Treat mismatches as evidence to inspect the bytes again.

## Scope of the changes since upstream

| Addition | Decision and reason |
| --- | --- |
| Frame recovery, multi-DP decoding and low-power support | Keep. An incorrect boundary or command can hide the very change being investigated. |
| Per-input tracker, frame details, CSV and dual UART | Keep. These connect a physical action to a value and the original bytes without merging devices. |
| XML field layouts from PR 5 | Keep as optional annotations. They document known scaling, codes and repeated records without requiring a custom build. |
| Automatic product selection | Remove. Partial recordings lack identity and a matching report alone cannot establish the meaning of every DP. Keep identity as a cross-check. |
| Weekly schedules, special clock and flag formatters, extended RGB layouts | Remove from the schema and example. The recordings do not establish those interpretations. Existing custom XML using removed attributes needs updating. |

## Testing

Run `sh tests/mono.sh` from the repository root with Mono development tools, Xvfb and xauth. The tests cover framing, malformed input, profile validation, recorded DP counts and form replay. The manifest includes duplicate exports and backups. Counts measure replay coverage, not independent device confirmations. Form tests simulate UART callbacks and do not verify physical serial hardware.
