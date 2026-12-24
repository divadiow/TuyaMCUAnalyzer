# TuyaMCUAnalyzer

Inspect TuyaMCU serial traffic and work out which datapoints control or report a device's behaviour. Use the results to add device support to [OpenBeken](https://github.com/openshwprojects/OpenBK7231T_App).

1. Open an **Example**, load a binary or text capture, paste hex and click **Decode**, or enable dual UART capture.
2. Start with **Protocol → Auto** and the generic decoder. Change one thing on the device and look for changes in the datapoint list. Compare writes with reports. The tracker shows decimal IDs and the packet table shows hexadecimal IDs.
3. Double-click a datapoint to find its latest frame. Double-click a decoded row for the full packet. Copy raw data for replay or export the visible rows as CSV.

Each input has its own history, protocol and optional profile. Switch inputs from the toolbar. **Clear all** removes every recording in memory. Save anything you need first.

See the [decoder guide](Decoder.md) for protocol selection, UART recovery, device examples, XML and tests.

## Building

Open the WinForms solution in Visual Studio with the appropriate .NET Framework targeting pack. The project retains its .NET 2.0 target for compatibility. Windows CI builds against .NET Framework 4.8. Linux tests use Mono.

## Earlier versions

Ver 0.2:
![image](https://user-images.githubusercontent.com/85486843/235418671-03ec416c-eef0-40b2-97a7-c41c0b4d757b.png)
Ver 0.1:
![image](https://user-images.githubusercontent.com/85486843/230483065-1a87ef91-b144-43b4-b200-9cf3f1f408d4.png)
