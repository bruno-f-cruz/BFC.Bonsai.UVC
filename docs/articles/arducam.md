---
uid: uvc-arducam
---

# Example: Arducam

`ArducamCapture` narrows the camera lookup to Arducam modules and sets a few values in code. Save it as `Extensions/ArducamCapture.cs` next to your workflow:

[!code-csharp[](../examples/ArducamCapture.cs)]

- **Constructor**: defaults for new nodes; still editable in the property grid.
- **`SelectDevice`**: keeps only cameras with the Arducam USB ids, then lets `SerialNumber` and `DeviceName` choose among them as usual. With one Arducam connected, both can stay empty.
- **`OnDeviceOpened`**: reads the camera's focus range and turns `FocusFraction` (0 to 1) into a `Focus` value.

## Burning a serial

Arducam modules can have a serial number burned into them, which is what `SerialNumber` selects. Use Arducam's **Serial Number Tool** (USB 2.0) or **UVC Config Tool** (USB 3.0) from the [Arducam UVC documentation](https://docs.arducam.com/UVC-Camera/UVC-Camera-Configuration-Guide/). Connect only the camera being burned, write a **unique** serial, then replug it; the `SerialNumber` drop-down should list it.
