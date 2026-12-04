# BFC.Bonsai.ArduCam

A [Bonsai](https://bonsai-rx.org) package to capture from [Arducam](https://www.arducam.com) USB (UVC) cameras, selected by the **serial number burned into the camera** instead of a fragile device index, with live controls for focus, exposure, gain and more.

Windows only. Tested with the Arducam autofocus UVC modules (Sonix bridge, `VID_0C45&PID_6366`).

## Why a serial number?

Bonsai's stock `CameraCapture` picks a camera by index, which changes when cameras are replugged or the PC reboots. `ArducamCapture` finds the camera whose USB serial number matches `SerialNumber`, so a rig with several identical cameras always opens the right one.

## Usage

Add an **ArducamCapture** source and pick a camera from the `SerialNumber` drop-down (it lists every connected Arducam that has a serial). It emits `IplImage` frames at the camera's frame rate.

| Group | Properties |
| --- | --- |
| Device | `SerialNumber` |
| Stream | `Resolution` (drop-down of the sizes the camera supports for the chosen format, e.g. `1920x1080`), `FrameRate`, `PixelFormat` (drop-down of the formats the camera supports). Changing these restarts the capture. |
| Focus | `AutoFocus`, `Focus` |
| Exposure | `AutoExposure`, `Exposure` (log2 seconds), `Gain` |
| Color | `AutoWhiteBalance`, `WhiteBalance` (Kelvin) |
| Image | `Brightness`, `Contrast`, `Hue`, `Saturation`, `Sharpness`, `Gamma`, `BacklightCompensation` |

Every control is optional: **leave it unset and the camera keeps its own value**. Setting `Focus`, `Exposure` or `WhiteBalance` selects manual mode unless the matching `Auto…` property is on. Controls the camera does not support are ignored. Properties can be changed while the workflow runs, including through property mappings.

`SerialNumber` is read when the workflow starts; changing it while running has no effect until the next start.

The `Resolution` drop-down shows each mode's maximum frame rate, e.g. `1920x1080 (30 fps)`, and only lists sizes the camera offers for the selected `PixelFormat`. Typing an unsupported size or format in the property grid is rejected with the list of valid values. If the saved combination is not offered by the camera (e.g. after changing `PixelFormat`), the node stops with an error naming the valid sizes rather than silently streaming another mode. The visualizer shows the requested mode next to what is actually delivered (size and measured fps) and turns red when they differ or frames arrive slower than requested.

An error is also raised at start if the serial is empty, no camera has that serial, or **more than one** camera shares it (burn a unique serial into each camera).

### Visualizer

Double-click the node while the workflow runs to open the Dear ImGui visualizer: a live preview and a slider for every control the camera supports (ranges come from the camera). It is **two-way bound** to the node: moving a slider updates the node's property and the property grid, and changing a property in the workflow updates the slider. Use the per-control **Reset** buttons, or **Reset all**, to return to the values the node had when the visualizer opened.

> Values changed in the visualizer are stored in the node, so they are saved with the workflow when you save it. The Bonsai editor may not mark the workflow as modified for visualizer edits, so use *Save* explicitly.

## Burning a serial number into the camera

There is no command line tool: Arducam only provides a Windows GUI tool, so burn each camera by hand once.

1. Download Arducam's **Serial Number Tool** (USB 2.0 cameras) or **UVC Config Tool** (USB 3.0 cameras) from the [Arducam UVC documentation](https://docs.arducam.com/UVC-Camera/UVC-Camera-Configuration-Guide/).
2. Plug in **only the camera you are burning**. On a laptop, disable the built-in webcam in Device Manager first, or the tool may pick it.
3. Open the tool, click **Read**, type the new serial, click **Write** and wait for the success message.
4. Unplug and replug the camera.
5. Check it: Device Manager → *Universal Serial Bus devices* → *USB Composite Device* → Details → *Device instance path* should end with your serial (e.g. `USB\VID_0C45&PID_6366\SN0001`).

Give every camera a **unique** serial: stock cameras often have a blank or shared one. Some modules only support writing the serial with the latest firmware, and one forum report describes a failed write bricking the serial, so burn one camera first and check it still enumerates before doing the rest.

## How it works

The DirectShow video device list is matched to the USB device tree: each camera's video interface (`USB\VID_xxxx&PID_xxxx&MI_00\…`) is resolved to its parent USB device, whose instance id ends with the serial. The camera is opened through OpenCV at its DirectShow index, and controls are set through the DirectShow `IAMVideoProcAmp` / `IAMCameraControl` interfaces on a second handle, which works while the video streams.
