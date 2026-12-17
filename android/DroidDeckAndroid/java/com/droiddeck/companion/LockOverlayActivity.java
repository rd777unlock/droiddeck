package com.droiddeck.companion;

import android.app.Activity;
import android.app.admin.DevicePolicyManager;
import android.content.BroadcastReceiver;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.view.Gravity;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

/**
 * Transparent Contractual Payment Lock Screen using official Android Enterprise LockTask (Kiosk).
 * Always displays store name, due info, emergency call button and direct store support contact.
 * Unlocks immediately on ACTION_UNLOCK or releases Device Owner permanently on ACTION_CLEAR_OWNER.
 */
public class LockOverlayActivity extends Activity {
    public static final String ACTION_UNLOCK = "com.droiddeck.companion.ACTION_UNLOCK";
    public static final String ACTION_CLEAR_OWNER = "com.droiddeck.companion.ACTION_CLEAR_OWNER";

    private BroadcastReceiver controlReceiver;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);

        String store = getIntent().getStringExtra("store");
        String contact = getIntent().getStringExtra("contact");
        String due = getIntent().getStringExtra("due");
        boolean enableKiosk = getIntent().getBooleanExtra("kiosk", true);

        if (store == null || store.trim().isEmpty()) store = "Loja Parceira";
        if (contact == null || contact.trim().isEmpty()) contact = "Procure o atendimento da loja";
        if (due == null || due.trim().isEmpty()) due = "Consulte seu contrato de parcelamento";

        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setGravity(Gravity.CENTER);
        root.setBackgroundColor(Color.parseColor("#0F172A"));
        root.setPadding(64, 96, 64, 96);

        TextView badge = new TextView(this);
        badge.setText("GERENCIAMENTO CONTRATUAL · ANDROID ENTERPRISE");
        badge.setTextColor(Color.parseColor("#93C5FD"));
        badge.setTextSize(12f);
        badge.setGravity(Gravity.CENTER);
        root.addView(badge);

        TextView title = new TextView(this);
        title.setText("Aparelho temporariamente bloqueado");
        title.setTextColor(Color.WHITE);
        title.setTextSize(23f);
        title.setGravity(Gravity.CENTER);
        title.setPadding(0, 28, 0, 18);
        root.addView(title);

        TextView details = new TextView(this);
        details.setText("Estabelecimento: " + store + "\nParcela / Vencimento: " + due + "\nSuporte da loja: " + contact + "\n\nRegularize sua parcela junto à loja para liberar o uso imediatamente.");
        details.setTextColor(Color.parseColor("#CBD5E1"));
        details.setTextSize(15f);
        details.setGravity(Gravity.CENTER);
        details.setPadding(0, 0, 0, 42);
        root.addView(details);

        final String dialTarget = contact.replaceAll("[^0-9+*#]", "");
        if (!dialTarget.isEmpty()) {
            Button btnSupport = new Button(this);
            btnSupport.setText("Ligar para o Suporte (" + contact + ")");
            btnSupport.setOnClickListener(v -> {
                try {
                    startActivity(new Intent(Intent.ACTION_DIAL, Uri.parse("tel:" + dialTarget)));
                } catch (Exception ignored) { }
            });
            root.addView(btnSupport);
        }

        Button btnEmergency = new Button(this);
        btnEmergency.setText("Chamada de Emergência (190)");
        btnEmergency.setOnClickListener(v -> {
            try {
                startActivity(new Intent(Intent.ACTION_DIAL, Uri.parse("tel:190")));
            } catch (Exception ignored) { }
        });
        root.addView(btnEmergency);

        setContentView(root);

        if (enableKiosk) {
            activateOfficialLockTask();
        }

        controlReceiver = new BroadcastReceiver() {
            @Override
            public void onReceive(Context context, Intent intent) {
                String act = intent != null ? intent.getAction() : "";
                if (ACTION_UNLOCK.equals(act)) {
                    releaseKioskAndFinish(false);
                } else if (ACTION_CLEAR_OWNER.equals(act)) {
                    releaseKioskAndFinish(true);
                }
            }
        };
        IntentFilter filter = new IntentFilter();
        filter.addAction(ACTION_UNLOCK);
        filter.addAction(ACTION_CLEAR_OWNER);
        if (Build.VERSION.SDK_INT >= 33) {
            registerReceiver(controlReceiver, filter, Context.RECEIVER_EXPORTED);
        } else {
            registerReceiver(controlReceiver, filter);
        }
    }

    private void activateOfficialLockTask() {
        try {
            DevicePolicyManager dpm = (DevicePolicyManager) getSystemService(Context.DEVICE_POLICY_SERVICE);
            ComponentName admin = DroidDeckDeviceAdminReceiver.getComponentName(this);
            if (dpm != null && dpm.isDeviceOwnerApp(getPackageName())) {
                dpm.setLockTaskPackages(admin, new String[]{getPackageName(), "com.android.dialer", "com.google.android.dialer", "com.samsung.android.dialer"});
                startLockTask();
            }
        } catch (Exception ignored) { }
    }

    private void releaseKioskAndFinish(boolean clearDeviceOwner) {
        try { stopLockTask(); } catch (Exception ignored) { }
        if (clearDeviceOwner) {
            try {
                DevicePolicyManager dpm = (DevicePolicyManager) getSystemService(Context.DEVICE_POLICY_SERVICE);
                if (dpm != null && dpm.isDeviceOwnerApp(getPackageName())) {
                    dpm.clearDeviceOwnerApp(getPackageName());
                    Toast.makeText(this, "Contrato quitado: MDM liberado definitivamente!", Toast.LENGTH_LONG).show();
                }
            } catch (Exception ignored) { }
        }
        finish();
    }

    @Override
    public void onBackPressed() {
        // Ignore Back while in contractual LockTask; release happens via ACTION_UNLOCK
    }

    @Override
    protected void onDestroy() {
        try { if (controlReceiver != null) unregisterReceiver(controlReceiver); } catch (Exception ignored) { }
        super.onDestroy();
    }
}
