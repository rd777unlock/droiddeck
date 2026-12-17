package com.droiddeck.companion;

import android.app.admin.DeviceAdminReceiver;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.widget.Toast;

/**
 * Official Android Enterprise Device Admin / Device Owner receiver.
 * Provisioned transparently on a freshly reset device via:
 *   adb shell dpm set-device-owner com.droiddeck.companion/.DroidDeckDeviceAdminReceiver
 * Released cleanly upon contract payoff via clearDeviceOwnerApp().
 */
public class DroidDeckDeviceAdminReceiver extends DeviceAdminReceiver {

    public static ComponentName getComponentName(Context context) {
        return new ComponentName(context.getApplicationContext(), DroidDeckDeviceAdminReceiver.class);
    }

    @Override
    public void onEnabled(Context context, Intent intent) {
        Toast.makeText(context, "DroidDeck MDM Enterprise ativado", Toast.LENGTH_SHORT).show();
    }

    @Override
    public void onDisabled(Context context, Intent intent) {
        Toast.makeText(context, "DroidDeck MDM liberado", Toast.LENGTH_SHORT).show();
    }
}
