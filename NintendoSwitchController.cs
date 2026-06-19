using System.Diagnostics;

namespace ByteTerrace.Interop.GamePad;

public sealed class NintendoSwitchController
{
    private const byte DisableUsbTimeoutCommand = 0x04;
    private const byte EnableFastBaudRateCommand = 0x03;
    private const byte EnableUartCommand = 0x01;
    private const byte HandshakeCommand = 0x02;
    private const byte InertialMeasurementUnitCommand = 0x40;
    private const byte InitCommandInputReportId = 0x81;
    private const byte InitCommandOutputReportId = 0x80;
    private const byte PlayerLightsCommand = 0x30;
    private const byte SubcommandInputReportId = 0x01;
    private const byte SubcommandOutputReportId = 0x21;

    const int ReportSizeInBytes = 64;

    private static ReadOnlySpan<byte> DefaultRumblePacket => [0x00, 0x01, 0x40, 0x40, 0x00, 0x01, 0x40, 0x40,];

    private readonly HumanInterfaceDevice m_device;
    private readonly byte[] m_requestBuffer;
    private readonly byte[] m_responseBuffer;

    private byte m_packetId;

    public NintendoSwitchController(HumanInterfaceDevice device) {
        m_device = device;
        m_packetId = byte.MinValue;
        m_requestBuffer = new byte[ReportSizeInBytes];
        m_responseBuffer = new byte[ReportSizeInBytes];
    }

    private async ValueTask<bool> SendInitCommand(
        byte command,
        bool waitForAck = true,
        CancellationToken cancellationToken = default
    ) {
        const uint MaximumNumberOfAttempts = 64U;
        const uint WriteAttemptInterval = 7U;

        var device = m_device;
        var requestBuffer = m_requestBuffer;
        var response = m_responseBuffer;
        var result = false;

        requestBuffer[0] = InitCommandOutputReportId;
        requestBuffer[1] = command;

        response.AsSpan().Clear();

        for (var attempts = uint.MinValue; (MaximumNumberOfAttempts > attempts); ++attempts) {
            if (uint.MinValue == (attempts % WriteAttemptInterval)) {
                await device.WriteAsync(
                    buffer: requestBuffer,
                    cancellationToken: cancellationToken
                );
                await Task.Delay(
                    cancellationToken: cancellationToken,
                    millisecondsDelay: 12
                );

                if (!waitForAck) {
                    result = true;

                    break;
                }
            }

            var numberOfBytesRead = await device.ReadAsync(
                buffer: response,
                cancellationToken: cancellationToken,
                timeoutInMilliseconds: 60
            );

            if ((1 < numberOfBytesRead) && (InitCommandInputReportId == response[0]) && (command == response[1])) {
                result = true;

                break;
            }
        }

        requestBuffer.AsSpan().Clear();

        Debug.Assert(condition: result);

        return result;
    }
    private async ValueTask<bool> SendSubcommand(
        byte command,
        CancellationToken cancellationToken = default
    ) {
        const uint MaximumNumberOfAttempts = 16U;

        var defaultRumblePacket = DefaultRumblePacket;
        var device = m_device;
        var packetId = m_packetId++;
        var requestBuffer = m_requestBuffer;
        var responseBuffer = m_responseBuffer;
        var result = false;

        requestBuffer[0] = SubcommandInputReportId;
        requestBuffer[1] = packetId;
        requestBuffer[10] = command;

        defaultRumblePacket.CopyTo(destination: requestBuffer.AsSpan()[2..]);
        responseBuffer.AsSpan().Clear();

        await device.WriteAsync(
            buffer: requestBuffer,
            cancellationToken: cancellationToken
        );
        await Task.Delay(
            cancellationToken: cancellationToken,
            millisecondsDelay: 12
        );

        for (var attempts = uint.MinValue; (MaximumNumberOfAttempts > attempts); ++attempts) {
            var numberOfBytesRead = await device.ReadAsync(
                buffer: responseBuffer,
                cancellationToken: cancellationToken,
                timeoutInMilliseconds: 60
            );

            if ((0 < numberOfBytesRead) && (SubcommandOutputReportId == responseBuffer[0]) && (command == responseBuffer[14])) {
                result = true;

                break;
            }
        }

        requestBuffer.AsSpan().Clear();

        Debug.Assert(condition: result);

        return result;
    }

    public async ValueTask InitializeAsync(
        byte playerLedState,
        CancellationToken cancellationToken = default
    ) {
        m_packetId = byte.MaxValue;
        _ = await SendInitCommand(
            cancellationToken: cancellationToken,
            command: EnableUartCommand
        );
        _ = await SendInitCommand(
            cancellationToken: cancellationToken,
            command: HandshakeCommand
        );
        _ = await SendInitCommand(
            cancellationToken: cancellationToken,
            command: EnableFastBaudRateCommand
        );
        _ = await SendInitCommand(
            cancellationToken: cancellationToken,
            command: HandshakeCommand
        );
        _ = await SendInitCommand(
            cancellationToken: cancellationToken,
            command: DisableUsbTimeoutCommand,
            waitForAck: false
        );

        var requestBuffer = m_requestBuffer;

        // dummy subcommand to start packet id at 0x00
        _ = await SendSubcommand(
            cancellationToken: cancellationToken,
            command: 0x33
        );

        // configure player lights
        requestBuffer[11] = playerLedState;
        _ = await SendSubcommand(
            cancellationToken: cancellationToken,
            command: PlayerLightsCommand
        );

        // enable integrated inertial measurement unit
        requestBuffer[11] = 0x01;
        _ = await SendSubcommand(
            cancellationToken: cancellationToken,
            command: InertialMeasurementUnitCommand
        );

        // set standard input report mode
        requestBuffer[11] = 0x30;
        _ = await SendSubcommand(
            cancellationToken: cancellationToken,
            command: 0x03
        );
    }
}
