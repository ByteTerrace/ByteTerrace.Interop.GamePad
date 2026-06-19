using ByteTerrace.Interop.GamePad;

do {
    var devices = new HashSet<HumanInterfaceDevice>();

#pragma warning disable CA1416
    foreach (var device in HumanInterfaceDevice.Enumerate()) {
        if (device.IsSupported()) {
            devices.Add(item: device);
        }
        else {
            device.Dispose();
        }
    }
#pragma warning restore CA1416

    var d = devices.SingleOrDefault();

    if (d is not null) {
        try {
            await new NintendoSwitchController(device: d).InitializeAsync(playerLedState: 0x01);
        }
        finally {
            d.Dispose();
        }
    }

    await Task.Delay(millisecondsDelay: 1250);
} while (true);
