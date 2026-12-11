namespace Gatesmith.Transport.Android;

using Gatesmith.Usb.Ftdi;
using global::Android.Hardware.Usb;

/// <summary>A claimed interface of an open UsbDeviceConnection, with its bulk endpoints.</summary>
internal sealed class AndroidUsbConnection(
    string name, UsbDeviceConnection connection, UsbInterface usbInterface, UsbEndpoint input, UsbEndpoint output)
    : IUsbConnection
{
    private const UsbAddressing VendorOut = (UsbAddressing)0x40;
    private const UsbAddressing VendorIn = (UsbAddressing)0xC0;

    public string Name => name;

    public int PacketSize => input.MaxPacketSize;

    public int ControlOut(byte request, ushort value, ushort index, int timeoutMs) =>
        connection.ControlTransfer(VendorOut, request, value, index, null, 0, timeoutMs);

    public int ControlIn(byte request, ushort value, ushort index, byte[] buffer, int timeoutMs) =>
        connection.ControlTransfer(VendorIn, request, value, index, buffer, buffer.Length, timeoutMs);

    public int BulkIn(byte[] buffer, int timeoutMs) =>
        connection.BulkTransfer(input, buffer, 0, buffer.Length, timeoutMs);

    public int BulkOut(byte[] buffer, int offset, int length, int timeoutMs) =>
        connection.BulkTransfer(output, buffer, offset, length, timeoutMs);

    public void Dispose()
    {
        connection.ReleaseInterface(usbInterface);
        connection.Close();
    }
}
