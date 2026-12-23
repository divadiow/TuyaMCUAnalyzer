# Tuya protocol profiles

Start with **Profile → Generic**. Import a binary capture, open a text file, paste hex or enable dual UART capture. Text accepts spaced or compact hex, mixed case and //R or //S direction markers. Each decoded datapoint has a separate row. Double-click a row for a selectable copy of the complete frame. Click any tracker header to sort. Click again to reverse the arrow. The order persists through capture and replay. ID and VCnt sort numerically, Type alphabetically. Values sorts numeric lists by displayed numbers and ranges by minimum then maximum. Text follows numbers in ascending order. Ties use ID. Filters and profile changes replay the capture without duplicating rows.

## Protocol selection

Auto uses the version, command and payload layout. A version byte alone cannot identify a device family. Select Standard for the Wi-Fi MCU protocol or Legacy for older battery modules when command numbers overlap. A question mark indicates ambiguity. A bad checksum stays visible and excludes the frame from tracking. A broken DP sequence is shown as a raw payload. An incomplete frame at the end of a file cannot be decoded.

The parser handles standard DP commands 06, 07 and 22, record reports 34/0B (nine metadata bytes before the first DP), record acknowledgements, and cache queries and responses 90. Legacy support includes 05 reports, 06 local time, 08 timestamped reports and 10 cache replies. Command labels for other services do not imply full payload decoding.

References include [Tuya Wi-Fi Basic Features](https://developer.tuya.com/en/docs/mcu-standard-protocol/MCUSDK-wifi-base?id=Kd2bxu84567gk), the [OpenBeken tuyamcu2 driver](https://github.com/divadiow/OpenBK7231T_App/blob/tuyamcu2/src/driver/drv_tuyaMCU.c) and the upstream battery cache sample.

## Optional annotations

The RGB controller example and capture are adapted from [theosoft / cam100in1 PR 5](https://github.com/openshwprojects/TuyaMCUAnalyzer/pull/5). Use this profile only for devices sharing that mapping. The profile is an interpretation, not evidence of the PID. Confirm meanings against actual device behaviour. DP29's ambiguous half-byte layout was omitted. Timing and vendor-specific fields are examples, not universal Tuya assignments.

Choose **Profile → Open XML profile** to load a version 1 profile. This format uses byte widths and checks the wire type. Convert earlier PR definitions before loading. Command fields begin at the first payload byte. DP fields begin at the first value byte. Numbers in the XML are decimal.

```xml
<Profile name="Example" version="1">
  <Enum name="Power">
    <Value value="0" name="off"/>
    <Value value="1" name="on"/>
  </Enum>
  <DP id="1" type="1" name="Relay">
    <Field name="state" bytes="1" enum="Power"/>
  </DP>
  <DP id="2" type="2" name="Humidity">
    <Field name="reading" bytes="4" scale="0.1" unit="%"/>
  </DP>
  <Command version="0" id="3" name="Network">
    <Field name="state" bytes="1"/>
  </Command>
</Profile>
```

Fields consume 1–4 unsigned big-endian bytes or 1–8 ASCII hex digits with asciiHex="true". A final Repeat element can contain fields repeated to the end of the value. The entire layout must fit exactly. A mismatch leaves the original generic value intact. The generic numeric tracker keeps signed 32-bit values.

## Testing

Run `sh tests/mono.sh` from the repository root with Mono development tools, Xvfb and xauth. The test suite builds against the 2.0 API, replays captures, checks malformed inputs and exercises the form. It requires no physical serial port. For hardware testing, check both UARTs, pause and resume, disconnect and reopen, and compare frame counts with an independent capture.
