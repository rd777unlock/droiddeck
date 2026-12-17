package com.droiddeck.companion;

import android.Manifest;
import android.app.Activity;
import android.app.ActivityManager;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageManager;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.StatFs;
import android.provider.Settings;
import android.widget.Button;
import android.widget.TextView;
import android.widget.Toast;

import java.io.File;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.util.Collections;
import java.util.Locale;

public class MainActivity extends Activity {
    private TextView txtStatusPill;
    private TextView txtHardwareInfo;
    private TextView txtLanEndpoint;
    private TextView txtKernelInfo;
    private Button btnToggleService;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        txtStatusPill = findViewById(R.id.txtStatusPill);
        txtHardwareInfo = findViewById(R.id.txtHardwareInfo);
        txtLanEndpoint = findViewById(R.id.txtLanEndpoint);
        txtKernelInfo = findViewById(R.id.txtKernelInfo);
        btnToggleService = findViewById(R.id.btnToggleService);

        Button btnRefresh = findViewById(R.id.btnRefresh);
        Button btnDevOptions = findViewById(R.id.btnDevOptions);
        Button btnCopyIp = findViewById(R.id.btnCopyIp);

        btnRefresh.setOnClickListener(v -> {
            refreshInfo();
            Toast.makeText(this, "Telemetria atualizada", Toast.LENGTH_SHORT).show();
        });

        btnToggleService.setOnClickListener(v -> {
            Intent svc = new Intent(this, PersistentBridgeService.class);
            if (PersistentBridgeService.isRunning) {
                stopService(svc);
                Toast.makeText(this, "Modo persistente pausado", Toast.LENGTH_SHORT).show();
            } else {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
                    startForegroundService(svc);
                } else {
                    startService(svc);
                }
                Toast.makeText(this, "Ponte LAN persistente ativa na porta 47821", Toast.LENGTH_SHORT).show();
            }
            txtStatusPill.postDelayed(this::refreshInfo, 250);
        });

        btnDevOptions.setOnClickListener(v -> {
            try {
                startActivity(new Intent(Settings.ACTION_APPLICATION_DEVELOPMENT_SETTINGS));
            } catch (Exception e) {
                startActivity(new Intent(Settings.ACTION_SETTINGS));
            }
        });

        btnCopyIp.setOnClickListener(v -> {
            String ip = getLocalIpAddress();
            String endpoint = ip + ":5555";
            ClipboardManager cm = (ClipboardManager) getSystemService(Context.CLIPBOARD_SERVICE);
            if (cm != null) {
                cm.setPrimaryClip(ClipData.newPlainText("DroidDeck ADB", endpoint));
                Toast.makeText(this, "Copiado: " + endpoint, Toast.LENGTH_SHORT).show();
            }
        });

        if (Build.VERSION.SDK_INT >= 33
                && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, 1001);
        }

        refreshInfo();
    }

    @Override
    protected void onResume() {
        super.onResume();
        refreshInfo();
    }

    private void refreshInfo() {
        String ip = getLocalIpAddress();
        txtStatusPill.setText(PersistentBridgeService.isRunning ? "Persistente ON" : "Pronto");
        btnToggleService.setText(PersistentBridgeService.isRunning
                ? "Parar Modo Persistente (Porta 47821)"
                : "Ativar Modo Persistente (Ponte LAN)");
        txtLanEndpoint.setText("ADB Wi-Fi: " + ip + ":5555  ·  API: http://" + ip + ":47821/status");

        Intent batt = registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        int rawLevel = batt != null ? batt.getIntExtra(BatteryManager.EXTRA_LEVEL, -1) : -1;
        int scale = batt != null ? batt.getIntExtra(BatteryManager.EXTRA_SCALE, 100) : 100;
        int level = (rawLevel >= 0 && scale > 0) ? Math.round((rawLevel * 100f) / scale) : -1;
        int tempTenths = batt != null ? batt.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, 0) : 0;

        ActivityManager am = (ActivityManager) getSystemService(Context.ACTIVITY_SERVICE);
        ActivityManager.MemoryInfo mi = new ActivityManager.MemoryInfo();
        if (am != null) am.getMemoryInfo(mi);
        double freeRam = mi.availMem / (1024.0 * 1024.0 * 1024.0);
        double totalRam = mi.totalMem / (1024.0 * 1024.0 * 1024.0);

        StatFs stat = new StatFs(Environment.getDataDirectory().getPath());
        double freeGb = (stat.getAvailableBlocksLong() * stat.getBlockSizeLong()) / (1024.0 * 1024.0 * 1024.0);
        double totalGb = (stat.getBlockCountLong() * stat.getBlockSizeLong()) / (1024.0 * 1024.0 * 1024.0);

        String hw = String.format(Locale.ROOT,
                "Modelo: %s %s (%s)\nAndroid: %s (API %d)\nBateria: %d%% · %.1f °C\nRAM: %.1f GB livres de %.1f GB\nArmazenamento: %.1f GB livres de %.1f GB",
                Build.MANUFACTURER, Build.MODEL, Build.DEVICE,
                Build.VERSION.RELEASE, Build.VERSION.SDK_INT,
                level, tempTenths / 10.0,
                freeRam, totalRam,
                freeGb, totalGb);
        txtHardwareInfo.setText(hw);

        String kernel = System.getProperty("os.version", "desconhecido");
        String abi = Build.SUPPORTED_ABIS.length > 0 ? Build.SUPPORTED_ABIS[0] : "—";
        boolean hasSu = new File("/system/bin/su").exists() || new File("/system/xbin/su").exists() || new File("/sbin/su").exists();
        String rootPart = Build.VERSION.SDK_INT >= 33 ? "init_boot (Android 13+ GKI)" : "boot";

        String kInfo = String.format(Locale.ROOT,
                "Kernel: %s\nArquitetura: %s\nPartição Root recomendada: %s\nBinário su: %s\nFingerprint: %s",
                kernel, abi, rootPart,
                hasSu ? "Detectado" : "Padrão (sem root)",
                Build.FINGERPRINT);
        txtKernelInfo.setText(kInfo);
    }

    public static String getLocalIpAddress() {
        String fallback = null;
        try {
            for (NetworkInterface nif : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!nif.isUp() || nif.isLoopback()) continue;
                String name = nif.getName() != null ? nif.getName().toLowerCase(Locale.ROOT) : "";
                boolean preferred = name.startsWith("wlan") || name.startsWith("eth") || name.startsWith("en");
                for (InetAddress addr : Collections.list(nif.getInetAddresses())) {
                    if (addr instanceof Inet4Address && !addr.isLoopbackAddress()) {
                        String host = addr.getHostAddress();
                        if (preferred) return host;
                        if (fallback == null) fallback = host;
                    }
                }
            }
        } catch (Exception ignored) { }
        return fallback != null ? fallback : "127.0.0.1";
    }
}
