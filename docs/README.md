# BFC.Bonsai.UVC

A [Bonsai](https://bonsai-rx.org) package to capture from USB (UVC) cameras, selected by the **serial number burned into the camera** instead of a fragile device index, with live controls for focus, exposure, gain and more.

Windows only. Works with any UVC camera that reports a USB serial number. Tested with the Arducam 8MP IMX179 autofocus module (Sonix bridge, `VID_0C45&PID_6366`). Cameras whose serial is not unique per unit (common on built-in laptop webcams) cannot be told apart; burn a unique serial where the vendor allows it.

## Why a serial number?

Bonsai's stock `CameraCapture` picks a camera by index, which changes when cameras are replugged or the PC reboots. `UvcCapture` finds the camera whose USB serial number matches `SerialNumber`, so a rig with several identical cameras always opens the right one.

## Usage

Add an **UvcCapture** source and pick a camera from the `SerialNumber` drop-down (it lists every connected USB camera that has a serial). It emits `IplImage` frames at the camera's frame rate.

| Group | Properties |
| --- | --- |
| Device | `SerialNumber` |
| Stream | `Mode`: one drop-down with every mode the camera offers (pixel format, resolution and frame rate), e.g. `MJPG 1920x1080 @ 30 fps`. Changing it restarts the capture. |
| Focus | `AutoFocus`, `Focus` |
| Exposure | `AutoExposure`, `Exposure` (log2 seconds), `Gain` |
| Color | `AutoWhiteBalance`, `WhiteBalance` (Kelvin) |
| Image | `Brightness`, `Contrast`, `Hue`, `Saturation`, `Sharpness`, `Gamma`, `BacklightCompensation` |

Every control is optional: **leave it unset and the camera keeps its own value**. Setting `Focus`, `Exposure` or `WhiteBalance` selects manual mode unless the matching `Auto…` property is on. Controls the camera does not support are ignored. Properties can be changed while the workflow runs, including through property mappings.

`SerialNumber` is read when the workflow starts; changing it while running has no effect until the next start.

`Mode` lists only what the camera reports, so the format, size and frame rate always go together. A typed mode the camera does not offer is rejected in the property grid with the list of valid ones, and a saved workflow whose mode the camera does not offer stops at start with the same message. The visualizer shows the requested mode next to what is actually delivered (size and measured fps) and turns red when they differ.

An error is also raised at start if the serial is empty, no camera has that serial, or **more than one** camera shares it (burn a unique serial into each camera). Each camera belongs to **one node**: a second `UvcCapture` with the same serial fails at start with "already in use".

### Visualizer

Double-click the node while the workflow runs to open the Dear ImGui visualizer: a live preview and a slider for every control the camera supports (ranges come from the camera). It is **two-way bound** to the node: moving a slider updates the node's property and the property grid, and changing a property in the workflow updates the slider. Use the per-control **Reset** buttons, or **Reset all**, to write the camera's default value (and turn auto back on where the camera supports it).

> Values changed in the visualizer are stored in the node, so they are saved with the workflow when you save it. The Bonsai editor may not mark the workflow as modified for visualizer edits, so use *Save* explicitly.

## Burning a serial number into an Arducam camera

There is no command line tool: Arducam only provides a Windows GUI tool, so burn each camera by hand once.

1. Download Arducam's **Serial Number Tool** (USB 2.0 cameras) or **UVC Config Tool** (USB 3.0 cameras) from the [Arducam UVC documentation](https://docs.arducam.com/UVC-Camera/UVC-Camera-Configuration-Guide/).
2. Plug in **only the camera you are burning**. On a laptop, disable the built-in webcam in Device Manager first, or the tool may pick it.
3. Open the tool, click **Read**, type the new serial, click **Write** and wait for the success message.
4. Unplug and replug the camera.
5. Check it: Device Manager → *Universal Serial Bus devices* → *USB Composite Device* → Details → *Device instance path* should end with your serial (e.g. `USB\VID_0C45&PID_6366\SN0001`).

Give every camera a **unique** serial: stock cameras often have a blank or shared one. Some modules only support writing the serial with the latest firmware, and one forum report describes a failed write bricking the serial, so burn one camera first and check it still enumerates before doing the rest.

## How it works

The DirectShow video device list is matched to the USB device tree: each camera's video interface (`USB\VID_xxxx&PID_xxxx&MI_00\…`) is resolved to its parent USB device, whose instance id ends with the serial. The camera is opened through OpenCV at its DirectShow index, and controls are set through the DirectShow `IAMVideoProcAmp` / `IAMCameraControl` interfaces on a second handle, which works while the video streams.
