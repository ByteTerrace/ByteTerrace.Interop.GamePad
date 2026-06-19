using System.Buffers;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Devices.HumanInterfaceDevice;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace ByteTerrace.Interop.GamePad;

public sealed class HumanInterfaceDevice : IDisposable
{
    const uint DISPOSED_FALSE = uint.MinValue;
    const uint DISPOSED_TRUE = 1U;
    const ushort KNOWN_VENDOR_MICROSOFT = 1118;
    const ushort KNOWN_VENDOR_NINTENDO = 1406;
    const ushort KNOWN_VENDOR_SONY = 1356;
    const ushort KNOWN_PRODUCTID_PLAYSTATION_DUAL_SENSE_WIRELESS_CONTROLLER_UNIVERSAL_SERIAL_BUS = 3302;    // Model: CFI-ZCT1W
    const ushort KNOWN_PRODUCTID_SWITCH_PRO_WIRELESS_CONTROLLER_UNIVERSAL_SERIAL_BUS = 8201;                // Model: HAC-013
    const ushort KNOWN_PRODUCTID_XBOX_WIRELESS_CONTROLLER_UNIVERSAL_SERIAL_BUS = 767;                       // Model: 1914
    const ushort KNOWN_PRODUCTID_XBOX_WIRELESS_CONTROLLER_WIRELESS_ADAPTER = 2834;                          // Model: 1914

    enum InitState : uint
    {
        Done = 0U,
        GetPath = 1U,
        GetFileStream = 2U,
        GetAttributes = 3U,
        GetPreparsedData = 4U,
        GetDeviceCapabilities = 5U,
        GetButtonCapabilities = 6U,
        GetValueCapabilities = 7U,
    }

    [SupportedOSPlatform(platformName: "windows5.1.2600")]
    private unsafe static HumanInterfaceDevice Create(
        SafeHandle deviceInfoSet,
        in SP_DEVICE_INTERFACE_DATA deviceInterfaceData
    ) {
        var attributes = default(HIDD_ATTRIBUTES);
        var buttonCapabilities = Array.Empty<HIDP_BUTTON_CAPS>();
        var deviceCapabilities = default(HIDP_CAPS);
        var devicePath = string.Empty;
        var deviceState = InitState.GetPath;
        var errorCode = WIN32_ERROR.NO_ERROR;
        var fileStream = default(FileStream?);
        var ntStatus = NTSTATUS.HIDP_STATUS_SUCCESS;
        var preparsedData = ((PHIDP_PREPARSED_DATA)nint.Zero);
        var valueCapabilities = Array.Empty<HIDP_VALUE_CAPS>();

        try {
            while (true) {
                switch (deviceState) {
                    case InitState.GetPath:
                        devicePath = GetPath(
                            deviceInfoSet: deviceInfoSet,
                            deviceInterfaceData: in deviceInterfaceData,
                            errorCode: out errorCode
                        );
                        deviceState = ((errorCode == WIN32_ERROR.NO_ERROR) ? InitState.GetFileStream : InitState.Done);

                        break;
                    case InitState.GetFileStream:
                        fileStream = GetFileStream(
                            devicePath: devicePath,
                            errorCode: out errorCode
                        );
                        deviceState = ((errorCode == WIN32_ERROR.NO_ERROR) ? InitState.GetAttributes : InitState.Done);

                        break;
                    case InitState.GetAttributes:
                        if (PInvoke.HidD_GetAttributes(
                            Attributes: out attributes,
                            HidDeviceObject: fileStream!.SafeFileHandle
                        )) {
                            deviceState = InitState.GetPreparsedData;
                        }
                        else {
                            errorCode = ((WIN32_ERROR)Marshal.GetLastPInvokeError());
                            deviceState = InitState.Done;
                        }

                        break;
                    case InitState.GetPreparsedData:
                        if (PInvoke.HidD_GetPreparsedData(
                            HidDeviceObject: fileStream!.SafeFileHandle,
                            PreparsedData: out preparsedData
                        )) {
                            deviceState = InitState.GetDeviceCapabilities;
                        }
                        else {
                            errorCode = ((WIN32_ERROR)Marshal.GetLastPInvokeError());
                            deviceState = InitState.Done;
                        }

                        break;
                    case InitState.GetDeviceCapabilities:
                        ntStatus = PInvoke.HidP_GetCaps(
                            Capabilities: out deviceCapabilities,
                            PreparsedData: preparsedData
                        );

                        if (ntStatus == NTSTATUS.HIDP_STATUS_SUCCESS) {
                            deviceState = InitState.GetButtonCapabilities;
                        }
                        else {
                            ThrowHelper.ThrowHumanInterfaceDeviceException(ntStatus);
                        }

                        break;
                    case InitState.GetButtonCapabilities:
                        var buttonCapabilitiesSize = deviceCapabilities.NumberInputButtonCaps;

                        if (ushort.MinValue < buttonCapabilitiesSize) {
                            buttonCapabilities = new HIDP_BUTTON_CAPS[buttonCapabilitiesSize];

                            var buttonCapsLength = buttonCapabilitiesSize;

                            fixed (HIDP_BUTTON_CAPS* pButtonCapabilities = buttonCapabilities) {
                                if (NTSTATUS.HIDP_STATUS_SUCCESS != (ntStatus = PInvoke.HidP_GetButtonCaps(
                                    ButtonCaps: pButtonCapabilities,
                                    ButtonCapsLength: ref buttonCapsLength,
                                    PreparsedData: preparsedData,
                                    ReportType: HIDP_REPORT_TYPE.HidP_Input
                                ))) {
                                    ThrowHelper.ThrowHumanInterfaceDeviceException(ntStatus: ntStatus);
                                }
                            }

                            Debug.Assert(condition: (buttonCapabilitiesSize == buttonCapsLength));
                        }

                        deviceState = InitState.GetValueCapabilities;

                        break;
                    case InitState.GetValueCapabilities:
                        var valueCapabilitiesSize = deviceCapabilities.NumberInputValueCaps;

                        if (ushort.MinValue < valueCapabilitiesSize) {
                            valueCapabilities = new HIDP_VALUE_CAPS[valueCapabilitiesSize];

                            var valueCapsLength = valueCapabilitiesSize;

                            fixed (HIDP_VALUE_CAPS* pValueCapabilities = valueCapabilities) {
                                if (NTSTATUS.HIDP_STATUS_SUCCESS != (ntStatus = PInvoke.HidP_GetValueCaps(
                                    PreparsedData: preparsedData,
                                    ReportType: HIDP_REPORT_TYPE.HidP_Input,
                                    ValueCaps: pValueCapabilities,
                                    ValueCapsLength: ref valueCapsLength
                                ))) {
                                    ThrowHelper.ThrowHumanInterfaceDeviceException(ntStatus: ntStatus);
                                }
                            }

                            Debug.Assert(condition: (valueCapabilitiesSize == valueCapsLength));
                        }

                        deviceState = InitState.Done;

                        break;
                    case InitState.Done:
                        return new HumanInterfaceDevice(
                            attributes: attributes,
                            buttonCapabilities: buttonCapabilities,
                            capabilities: deviceCapabilities,
                            devicePath: devicePath,
                            errorCode: errorCode,
                            fileStream: fileStream,
                            preparsedData: preparsedData,
                            valueCapabilities: valueCapabilities
                        );
                    default:
                        throw new NotSupportedException();
                }
            }
        }
        catch {
            if (nint.Zero != preparsedData) {
                _ = PInvoke.HidD_FreePreparsedData(PreparsedData: preparsedData);
            }

            fileStream?.Dispose();

            throw;
        }
    }
    [SupportedOSPlatform(platformName: "windows5.1.2600")]
    private static FileStream? GetFileStream(
        string devicePath,
        out WIN32_ERROR errorCode
    ) {
        var accessMode = FileAccess.ReadWrite;
        var deviceHandle = PInvoke.CreateFile(
            dwCreationDisposition: FILE_CREATION_DISPOSITION.OPEN_EXISTING,
            dwDesiredAccess: ((uint)(GENERIC_ACCESS_RIGHTS.GENERIC_READ | GENERIC_ACCESS_RIGHTS.GENERIC_WRITE)),
            dwFlagsAndAttributes: FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED,
            dwShareMode: (FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE),
            hTemplateFile: default,
            lpFileName: devicePath,
            lpSecurityAttributes: null
        );
        var fileStream = default(FileStream?);

        errorCode = (deviceHandle.IsInvalid ? (WIN32_ERROR)Marshal.GetLastPInvokeError() : WIN32_ERROR.NO_ERROR);

        if (WIN32_ERROR.ERROR_ACCESS_DENIED == errorCode) { // try read-only
            deviceHandle = PInvoke.CreateFile(
                dwCreationDisposition: FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                dwDesiredAccess: ((uint)GENERIC_ACCESS_RIGHTS.GENERIC_READ),
                dwFlagsAndAttributes: FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED,
                dwShareMode: (FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE),
                hTemplateFile: default,
                lpFileName: devicePath,
                lpSecurityAttributes: null
            );
            errorCode = (deviceHandle.IsInvalid ? (WIN32_ERROR)Marshal.GetLastPInvokeError() : WIN32_ERROR.NO_ERROR);
            accessMode = FileAccess.Read;
        }

        if (WIN32_ERROR.ERROR_ACCESS_DENIED == errorCode) { // try write-only
            deviceHandle = PInvoke.CreateFile(
                dwCreationDisposition: FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                dwDesiredAccess: ((uint)GENERIC_ACCESS_RIGHTS.GENERIC_WRITE),
                dwFlagsAndAttributes: FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED,
                dwShareMode: (FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE),
                hTemplateFile: default,
                lpFileName: devicePath,
                lpSecurityAttributes: null
            );
            errorCode = (deviceHandle.IsInvalid ? (WIN32_ERROR)Marshal.GetLastPInvokeError() : WIN32_ERROR.NO_ERROR);
            accessMode = FileAccess.Write;
        }

        if (WIN32_ERROR.ERROR_SHARING_VIOLATION == errorCode) { // try read-only, read share
            deviceHandle = PInvoke.CreateFile(
                dwCreationDisposition: FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                dwDesiredAccess: ((uint)GENERIC_ACCESS_RIGHTS.GENERIC_READ),
                dwFlagsAndAttributes: FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED,
                dwShareMode: FILE_SHARE_MODE.FILE_SHARE_READ,
                hTemplateFile: default,
                lpFileName: devicePath,
                lpSecurityAttributes: null
            );
            errorCode = (deviceHandle.IsInvalid ? (WIN32_ERROR)Marshal.GetLastPInvokeError() : WIN32_ERROR.NO_ERROR);
            accessMode = FileAccess.Read;
        }

        if (WIN32_ERROR.ERROR_SHARING_VIOLATION == errorCode) { // try read-only, none share
            deviceHandle = PInvoke.CreateFile(
                dwCreationDisposition: FILE_CREATION_DISPOSITION.OPEN_EXISTING,
                dwDesiredAccess: ((uint)GENERIC_ACCESS_RIGHTS.GENERIC_READ),
                dwFlagsAndAttributes: FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OVERLAPPED,
                dwShareMode: FILE_SHARE_MODE.FILE_SHARE_NONE,
                hTemplateFile: default,
                lpFileName: devicePath,
                lpSecurityAttributes: null
            );
            errorCode = (deviceHandle.IsInvalid ? (WIN32_ERROR)Marshal.GetLastPInvokeError() : WIN32_ERROR.NO_ERROR);
            accessMode = FileAccess.Read;
        }

        if (WIN32_ERROR.NO_ERROR == errorCode) {
            fileStream = new FileStream(
                access: accessMode,
                bufferSize: 0,
                handle: deviceHandle,
                isAsync: true
            );
        }

        return fileStream;
    }
    [SupportedOSPlatform(platformName: "windows5.0")]
    private unsafe static string GetPath(
        SafeHandle deviceInfoSet,
        in SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        out WIN32_ERROR errorCode
    ) {
        var deviceInterfaceDetailDataSize = uint.MinValue;
        var devicePath = string.Empty;

        _ = PInvoke.SetupDiGetDeviceInterfaceDetail(
            DeviceInterfaceData: in deviceInterfaceData,
            DeviceInterfaceDetailData: null,
            DeviceInterfaceDetailDataSize: uint.MinValue,
            DeviceInfoData: null,
            DeviceInfoSet: deviceInfoSet,
            RequiredSize: &deviceInterfaceDetailDataSize
        );
        errorCode = ((WIN32_ERROR)Marshal.GetLastPInvokeError());

        if (WIN32_ERROR.ERROR_INSUFFICIENT_BUFFER == errorCode) {
            var deviceInterfaceDetailDataBuffer = ArrayPool<byte>.Shared.Rent(minimumLength: ((int)deviceInterfaceDetailDataSize));

            try {
                fixed (byte* pDeviceInterfaceDetailDataBuffer = deviceInterfaceDetailDataBuffer) {
                    var deviceInterfaceDetail = ((SP_DEVICE_INTERFACE_DETAIL_DATA_W*)pDeviceInterfaceDetailDataBuffer);

                    deviceInterfaceDetail->cbSize = ((uint)sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W));

                    if (!PInvoke.SetupDiGetDeviceInterfaceDetail(
                        DeviceInterfaceData: in deviceInterfaceData,
                        DeviceInterfaceDetailData: deviceInterfaceDetail,
                        DeviceInterfaceDetailDataSize: deviceInterfaceDetailDataSize,
                        DeviceInfoData: null,
                        DeviceInfoSet: deviceInfoSet,
                        RequiredSize: &deviceInterfaceDetailDataSize
                    )) {
                        errorCode = ((WIN32_ERROR)Marshal.GetLastPInvokeError());
                    }
                    else {
                        devicePath = new string(value: MemoryMarshal.CreateReadOnlySpanFromNullTerminated(value: ((char*)Unsafe.AsPointer(ref deviceInterfaceDetail->DevicePath.e0))));
                        errorCode = WIN32_ERROR.NO_ERROR;
                    }
                }
            }
            finally {
                ArrayPool<byte>.Shared.Return(array: deviceInterfaceDetailDataBuffer);
            }
        }

        return devicePath;
    }

    [SupportedOSPlatform(platformName: "windows5.1.2600")]
    public static IEnumerable<HumanInterfaceDevice> Enumerate() {
        using var deviceInfoSet = PInvoke.SetupDiGetClassDevs(
            ClassGuid: PInvoke.GUID_DEVINTERFACE_HID,
            Enumerator: null,
            Flags: (SETUP_DI_GET_CLASS_DEVS_FLAGS.DIGCF_DEVICEINTERFACE | SETUP_DI_GET_CLASS_DEVS_FLAGS.DIGCF_PRESENT),
            hwndParent: HWND.Null
        );

        if (deviceInfoSet.IsInvalid) {
            ThrowHelper.ThrowLastWin32Exception(
                errorCode: ((WIN32_ERROR)Marshal.GetLastPInvokeError()),
                source: nameof(PInvoke.SetupDiGetClassDevs)
            );
        }

        var memberIndex = uint.MinValue;

        while (true) {
            var deviceInterfaceData = new SP_DEVICE_INTERFACE_DATA() {
                cbSize = ((uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()),
            };

            if (!PInvoke.SetupDiEnumDeviceInterfaces(
                DeviceInfoData: null,
                DeviceInfoSet: deviceInfoSet,
                DeviceInterfaceData: ref deviceInterfaceData,
                InterfaceClassGuid: in PInvoke.GUID_DEVINTERFACE_HID,
                MemberIndex: memberIndex++
            )) {
                var errorCode = ((WIN32_ERROR)Marshal.GetLastPInvokeError());

                if (WIN32_ERROR.ERROR_NO_MORE_ITEMS != errorCode) {
                    ThrowHelper.ThrowLastWin32Exception(
                        errorCode: errorCode,
                        source: nameof(PInvoke.SetupDiEnumDeviceInterfaces)
                    );
                }

                break;
            }

            yield return Create(
                deviceInfoSet: deviceInfoSet,
                deviceInterfaceData: in deviceInterfaceData
            );
        }
    }

    private readonly HIDD_ATTRIBUTES m_attributes;
    private readonly IReadOnlyCollection<HIDP_BUTTON_CAPS> m_buttonCapabilities;
    private readonly HIDP_CAPS m_capabilities;
    private readonly string m_devicePath;
    private readonly WIN32_ERROR m_errorCode;
    private readonly FileStream? m_fileStream;
    private readonly IReadOnlyCollection<HIDP_VALUE_CAPS> m_valueCapabilities;

    private uint m_isDisposed = DISPOSED_FALSE;
    private PHIDP_PREPARSED_DATA m_preparsedData = ((PHIDP_PREPARSED_DATA)nint.Zero);

    public HIDD_ATTRIBUTES Attributes { get => m_attributes; }
    public IReadOnlyCollection<HIDP_BUTTON_CAPS> ButtonCapabilities { get => m_buttonCapabilities; }
    public HIDP_CAPS Capabilities { get => m_capabilities; }
    public string DevicePath { get => m_devicePath; }
    public WIN32_ERROR ErrorCode { get => m_errorCode; }
    public PHIDP_PREPARSED_DATA PreparsedData { get => m_preparsedData; }
    public IReadOnlyCollection<HIDP_VALUE_CAPS> ValueCapabilities { get => m_valueCapabilities; }

    private HumanInterfaceDevice(
        HIDD_ATTRIBUTES attributes,
        IReadOnlyCollection<HIDP_BUTTON_CAPS> buttonCapabilities,
        HIDP_CAPS capabilities,
        string devicePath,
        WIN32_ERROR errorCode,
        FileStream? fileStream,
        PHIDP_PREPARSED_DATA preparsedData,
        IReadOnlyCollection<HIDP_VALUE_CAPS> valueCapabilities
    ) {
        m_attributes = attributes;
        m_buttonCapabilities = buttonCapabilities;
        m_capabilities = capabilities;
        m_devicePath = devicePath;
        m_errorCode = errorCode;
        m_fileStream = fileStream;
        m_preparsedData = preparsedData;
        m_valueCapabilities = valueCapabilities;
    }

    ~HumanInterfaceDevice() => Dispose(disposing: false);

    private void Dispose(bool disposing) {
        if (DISPOSED_FALSE == Interlocked.CompareExchange(
            comparand: DISPOSED_FALSE,
            location1: ref m_isDisposed,
            value: DISPOSED_TRUE
        )) {
            if (disposing) {
                m_fileStream?.Dispose();
            }

            if (nint.Zero != m_preparsedData) {
                _ = PInvoke.HidD_FreePreparsedData(PreparsedData: m_preparsedData);
                m_preparsedData = ((PHIDP_PREPARSED_DATA)nint.Zero);
            }
        }
    }

    public void Dispose() {
        Dispose(disposing: true);
        GC.SuppressFinalize(obj: this);
    }
    public bool Equals(HumanInterfaceDevice? other) => ((other is not null) && string.Equals(
        a: m_devicePath,
        b: other.m_devicePath,
        comparisonType: StringComparison.Ordinal
    ));
    public override bool Equals(object? obj) => Equals(other: (obj as HumanInterfaceDevice));
    public override int GetHashCode() => (m_devicePath?.GetHashCode() ?? 0);
    public bool IsSupported() {
        var attributes = m_attributes;
        var result = false;

        switch (attributes.VendorID) {
            case KNOWN_VENDOR_MICROSOFT:
            case KNOWN_VENDOR_NINTENDO:
            case KNOWN_VENDOR_SONY:
                switch (attributes.ProductID) {
                    case KNOWN_PRODUCTID_PLAYSTATION_DUAL_SENSE_WIRELESS_CONTROLLER_UNIVERSAL_SERIAL_BUS:
                    case KNOWN_PRODUCTID_SWITCH_PRO_WIRELESS_CONTROLLER_UNIVERSAL_SERIAL_BUS:
                    case KNOWN_PRODUCTID_XBOX_WIRELESS_CONTROLLER_UNIVERSAL_SERIAL_BUS:
                    case KNOWN_PRODUCTID_XBOX_WIRELESS_CONTROLLER_WIRELESS_ADAPTER:
                        result = true;

                        break;
                    default:
                        break;
                }

                break;
            default:
                break;
        }

        return result;
    }
    public async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        bool throwOnTimeout = false,
        int timeoutInMilliseconds = 120,
        CancellationToken cancellationToken = default
    ) {
        var fileStream = m_fileStream;
        var numberOfBytesRead = 0;

        if (fileStream is not null) {
            using var limitCancellationTokenSource = new CancellationTokenSource(millisecondsDelay: timeoutInMilliseconds);

            try {
                using var linkedCancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(
                    token1: cancellationToken,
                    token2: limitCancellationTokenSource.Token
                );

                numberOfBytesRead = await fileStream.ReadAsync(
                    buffer: buffer,
                    cancellationToken: linkedCancellationTokenSource.Token
                );
            }
            catch (OperationCanceledException) when (limitCancellationTokenSource.IsCancellationRequested) {
                if (throwOnTimeout) {
                    throw;
                }
            }
        }

        return numberOfBytesRead;
    }
    public async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    ) {
        var fileStream = m_fileStream;

        if (fileStream is not null) {
            await fileStream.WriteAsync(
                buffer: buffer,
                cancellationToken: cancellationToken
            );
        }
    }
}
