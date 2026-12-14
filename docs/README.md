# BFC.Bonsai.UVC

A [Bonsai](https://bonsai-rx.org) package to capture from USB video class (UVC) cameras: most webcams and USB camera modules. **Windows only.**

It provides one node, **`UvcCapture`**, a source that emits a `UvcDataFrame` per frame (the image and its timestamps), with every standard UVC control as a property and a live visualizer. Everything (listing cameras, frames and controls) goes through Windows Media Foundation, which talks to the camera over UVC.

:::workflow
![A UvcCapture source](~/workflows/uvc-capture.bonsai)
:::

## Usage

- **Choosing the camera**: `SerialNumber` and `DeviceName`, both with drop-downs of the connected cameras.

  | `SerialNumber` | `DeviceName` | Opens |
  | --- | --- | --- |
  | empty | empty | the first camera |
  | empty | set | the camera with that name; same-named cameras are numbered `#2`, `#3` in the order Windows lists them |
  | set | empty | the camera with that USB serial, on any port; an error if none or several report it |
  | set | set | the camera with that serial, after checking it has that name |

  Prefer `SerialNumber` when several identical cameras are connected: name numbering can change when cameras are replugged. Not every camera reports a serial.
- **`Mode`**: format, size and frame rate, e.g. `MJPG 1920x1080 @ 30 fps`. The drop-down lists what the camera sends natively; type a lower rate if the mode supports one. Unsupported modes are rejected.
- **Controls**: `Focus`, `Exposure`, `Gain`, `WhiteBalance` (each with an `Auto…` switch where applicable), `Brightness`, `Contrast`, `Gamma`, `Zoom`, `PowerLineFrequency` (anti-flicker) and the other standard UVC controls. **Unset controls keep the camera's own value**, which the property grid shows with a star, e.g. `-6*`; type a value to set it. Ranges come from the camera, and every control can be changed while the workflow runs.

## Frames

Each `UvcDataFrame` has:

| Member | |
| --- | --- |
| `Image` | the frame, BGR |
| `DeviceTimestamp` | when the camera captured the frame, as the driver derives it from the camera's UVC clock (PTS/SCR); null if the camera does not send it |
| `SampleTime` | Media Foundation's presentation time |
| `Discontinuity` | true when the driver reports frames lost before this one (UVC has no frame counter) |
| `StartOfFrame`, `EndOfFrame`, `Metadata` | the raw UVC clock fields (PTS, STC, USB SOF counter) and the driver's metadata buffer; only when frame metadata is enabled, see below |

Every value comes from the camera or the Windows driver. The timestamps are in 100 ns units of the host's performance counter. Use a `MemberSelector` on `Image` where a node expects an image.

The raw UVC fields need the driver to pass frame metadata through, which Windows only does for cameras that opt in. To opt a camera in, add the `DWORD` value `MetadataBufferSizeInKB0` = `1` under the camera's device key, `HKLM\SYSTEM\CurrentControlSet\Enum\USB\VID_xxxx&PID_xxxx&MI_00\<instance>\Device Parameters` (as administrator), then replug the camera. `DeviceTimestamp` does not need this.

Double-click the running node for the **visualizer**: live video plus a slider for each control the camera supports, kept in sync with the properties.

## Extending

Derive from `UvcCapture` to change its behaviour without losing the controls or the visualizer:

- override **`SelectDevice`** to choose the camera another way, e.g. by USB vendor id;
- set properties in the **constructor** to give them different defaults;
- override **`OnDeviceOpened`** and call `device.InvokeAsync(backend => ...)` to run code against the open camera, including vendor extension units (`backend.GetExtensionUnitControl` / `SetExtensionUnitControl`).

Put the subclass in your workflow's `Extensions` folder (see [Scripting extensions](https://bonsai-rx.org/docs/articles/scripting-extensions.html)), or in your own library. See the **[Arducam example](xref:uvc-arducam)**.
