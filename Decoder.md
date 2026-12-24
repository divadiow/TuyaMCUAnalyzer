# Tuya protocol profiles

Start with **Profile → Generic**. Import a binary capture, open a text file, paste hex or enable dual UART capture. Text accepts spaced or compact hex, mixed case and //R or //S direction markers. Each decoded datapoint has a separate row. Double-click a row for a selectable copy of the complete frame. Click any tracker header to sort. Click again to reverse the arrow. The order persists through capture and replay. ID and VCnt sort numerically, Type alphabetically. Values sorts numeric lists by displayed numbers and ranges by minimum then maximum. Text follows numbers in ascending order. Ties use ID. Filters and profile changes replay the capture without duplicating rows.

## Protocol selection

Auto uses the version, command and payload layout. A version byte alone cannot identify a device family. Select Standard for the Wi-Fi MCU protocol or Legacy for older battery modules when command numbers overlap. A question mark indicates ambiguity. A bad checksum stays visible and excludes the frame from tracking. A broken DP sequence is shown as a raw payload. An incomplete frame at the end of a file cannot be decoded.

The parser handles standard DP commands 06, 07 and 22, record reports 34/0B (nine metadata bytes before the first DP), record acknowledgements, and cache queries and responses 90. Legacy support includes 05 reports, 06 local time, 08 timestamped reports and 10 cache replies. Command labels for other services do not imply full payload decoding.

References include [Tuya Wi-Fi Basic Features](https://developer.tuya.com/en/docs/mcu-standard-protocol/MCUSDK-wifi-base?id=Kd2bxu84567gk), the [OpenBeken tuyamcu2 driver](https://github.com/divadiow/OpenBK7231T_App/blob/tuyamcu2/src/driver/drv_tuyaMCU.c) and the upstream battery cache sample.

## Device profiles

The Profile menu discovers XML files in the profiles folder beside the executable, plus the original DP-Light.xml. Use **Rescan profiles** after adding files. Invalid entries are disabled with an error tooltip. **Open XML profile** also accepts a file elsewhere.

**Match product and firmware** is opt-in. A checksum-valid command 01 report must give one exact match for protocol byte, product ID (p) and MCU version (v). Only simple flat product objects are recognised. A missing, unsupported, conflicting or ambiguous identity leaves generic decoding in place. Each file or paste is independent. A late report also updates earlier rows in that input. Clear before switching devices on live UART. Keep files from different devices separate.

Manually choose a known profile for a capture without identification. A conflicting identity suppresses a device-specific profile. Manual selection cannot establish that an unidentified file belongs to a particular product. The original [RGB controller example from PR 5](https://github.com/openshwprojects/TuyaMCUAnalyzer/pull/5) has no product restriction and remains manual only.

### Recorded layouts

The table lists the supported subset of each device. The XML files contain the exact observed identities. Links provide device context. See [the sample manifest](tests/Captures.tsv) for file names, expected matches and DP counts in the repository.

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

For a reproducible example open **on_esp_rx_centerButton.txt** with matching enabled. DP2 contains 00000064 (100 decimal) and displays 10 %. The profile uses this definition.

```xml
<DP id="2" type="2" name="Brightness">
  <Field name="value" bytes="4" scale="0.1" unit=" %" />
</DP>
```

### XML version 1

The root Profile takes name and version="1". For automatic matching supply all three attributes pid, firmware and protocol. Command layouts use decimal version and id. DP layouts use decimal id and type. Fields start at the payload or DP value respectively. The original bytes and generic tracker stay available on a mismatch.

Fields consume 1–4 big-endian bytes or 1–8 ASCII hexadecimal digits with asciiHex="true". Use signed="true" for binary two's complement before scaling. Named Enum tables still work for unsigned values. A final Repeat consumes complete blocks to the end or enforces an explicit count. Use slotsPerDay and firstDay with count equal to seven times the number of slots per day for a known weekly layout.

Optional format values apply to unscaled unsigned binary fields. minutes is a two-byte minute of day. hourMinute is two binary bytes. weekday is a zero-based day and weekdays a low-seven-bit mask, both one byte with firstDay chosen from Mon through Sun. flags accepts Bit children with a zero-based index from the least significant bit and a name. Unnamed set bits remain visible. These formats do not establish a schedule for any particular thermostat.

## Testing

Run `sh tests/mono.sh` from the repository root with Mono development tools, Xvfb and xauth. The replay checks checksum-valid frames, automatic selection, mapped counts and rendered values. Backups and duplicate exports count as observations. Some .txt files contain binary data. Open those marked bin via the binary dialog. Parser boundary fixtures are separate from device evidence. UI tests feed recorded frames through UART callbacks without physical serial hardware.
