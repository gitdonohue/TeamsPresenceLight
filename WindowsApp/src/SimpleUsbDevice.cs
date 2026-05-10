//
// Copyright (c) 2025 Charles Donohue
// This code is licensed under MIT license (see LICENSE file for details)
//

using System;
using System.IO.Ports;
using System.Runtime.InteropServices;

namespace SimpleUsbDevice;

public record struct DeviceSettings(ushort Red, ushort Green, ushort Blue, ushort Servo);
public record struct NormalizedDeviceSettings(double Red = 0.0, double Green = 0.0, double Blue = 0.0, double Servo = 0.0)
{
    public DeviceSettings ToDeviceSettings()
    {
        ushort red = (ushort)(Math.Pow(Math.Clamp(Red, 0, 1), 2.0) * 65535.0f);
        ushort green = (ushort)(Math.Pow(Math.Clamp(Green, 0, 1), 2.0) * 65535.0f);
        ushort blue = (ushort)(Math.Pow(Math.Clamp(Blue, 0, 1), 2.0) * 65535.0f);
        ushort servo = (ushort)(Servo * 65535.0f);
        return new DeviceSettings(red, green, blue, servo);
    }
}

public class SimpleUsbDevice : IDisposable
{
    SerialPort SerialPort = new();

    public SimpleUsbDevice(string port)
    {
        SerialPort.PortName = port;
        SerialPort.BaudRate = 115200;
        SerialPort.Handshake = Handshake.XOnXOff;
        SerialPort.DtrEnable = true;
        SerialPort.WriteTimeout = 50;

        SerialPort.DataReceived += SerialPort_DataReceived;
    }

    private void SerialPort_DataReceived(object sender, SerialDataReceivedEventArgs e)
    {
        int bytesToRead = SerialPort.BytesToRead;
        if (bytesToRead > 0)
        {
            byte[] buffer = new byte[bytesToRead];
            SerialPort.Read(buffer, 0, bytesToRead);
            string hexString = BitConverter.ToString(buffer).Replace("-", " ");
            System.Diagnostics.Debug.WriteLine($"Received data (hex): {hexString}");
        }
    }

    public void Dispose()
    {
        if (SerialPort.IsOpen)
        {
            SerialPort.Close();
        }
    }

    public void SetComPort(string port)
    {
        if (SerialPort.PortName != port)
        {
            if (SerialPort.IsOpen)
            {
                SerialPort.Close();
            }
            SerialPort.PortName = port;
        }
    }

    public static System.Collections.Generic.IEnumerable<string> GetPortNames() => SerialPort.GetPortNames();

    public bool SendCommand(NormalizedDeviceSettings settings) => SendCommand(settings.ToDeviceSettings());

    public bool SendCommand(DeviceSettings settings)
    {
        if (!SerialPort.IsOpen)
        {
            try
            {
                SerialPort.Open();
            }
            catch (Exception)
            {
                // port not found
                return false;
            }
        }

        if (SerialPort.IsOpen)
        {
            CommandPacket command = new CommandPacket
            {
                Magic = 0x4D,
                Flags = 0x00,
                LedGreen = settings.Green,
                LedRed = settings.Red,
                LedBlue = settings.Blue,
                Servo = settings.Servo,
            };
            byte[] buffer = StructToByteArray(command);
            try
            {
                SerialPort.Write(buffer, 0, buffer.Length);
                return true;
            }
            catch (System.IO.IOException)
            {
                // write timeout or device disconnected
                SerialPort.Close();
                return false;
            }
        }
        return false;
    }

    static byte[] StructToByteArray<T>(T structure) where T : struct
    {
        int size = Marshal.SizeOf(structure);
        byte[] byteArray = new byte[size];
        IntPtr ptr = Marshal.AllocHGlobal(size);

        try
        {
            Marshal.StructureToPtr(structure, ptr, true);
            Marshal.Copy(ptr, byteArray, 0, size);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }

        return byteArray;
    }
};

[StructLayout(LayoutKind.Sequential)]
record struct CommandPacket
{
    public byte Magic;
    public byte Flags;
    public ushort LedGreen;
    public ushort LedRed;
    public ushort LedBlue;
    public ushort Servo;
}
