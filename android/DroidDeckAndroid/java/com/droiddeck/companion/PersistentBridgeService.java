package com.droiddeck.companion;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.Service;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.os.Build;
import android.os.IBinder;

import org.json.JSONObject;

import java.io.BufferedReader;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;

public class PersistentBridgeService extends Service {
    public static volatile boolean isRunning = false;
    private static final String CHANNEL_ID = "droiddeck_persistent";
    private ServerSocket serverSocket;
    private Thread serverThread;

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        isRunning = true;
        startForegroundNotification();
        startLanServer();
        return START_STICKY;
    }

    private void startForegroundNotification() {
        NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && nm != null) {
            NotificationChannel ch = new NotificationChannel(CHANNEL_ID, "DroidDeck Ponte Persistente", NotificationManager.IMPORTANCE_LOW);
            nm.createNotificationChannel(ch);
            Notification n = new Notification.Builder(this, CHANNEL_ID)
                    .setContentTitle("DroidDeck 2.9 ativo")
                    .setContentText("Ponte LAN persistente pronta na porta 47821")
                    .setSmallIcon(R.mipmap.ic_launcher)
                    .setOngoing(true)
                    .build();
            if (Build.VERSION.SDK_INT >= 34) {
                startForeground(2701, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE);
            } else {
                startForeground(2701, n);
            }
        }
    }

    private void startLanServer() {
        if (serverThread != null && serverThread.isAlive()) return;
        serverThread = new Thread(() -> {
            try {
                serverSocket = new ServerSocket();
                serverSocket.setReuseAddress(true);
                serverSocket.bind(new InetSocketAddress(47821));
                while (isRunning && !serverSocket.isClosed()) {
                    try (Socket client = serverSocket.accept()) {
                        client.setSoTimeout(3000);
                        try {
                            BufferedReader in = new BufferedReader(new InputStreamReader(client.getInputStream(), StandardCharsets.UTF_8));
                            String line;
                            int lines = 0;
                            while (lines < 32 && (line = in.readLine()) != null && !line.isEmpty()) {
                                lines++;
                            }
                        } catch (Exception ignored) { }

                        JSONObject json = new JSONObject();
                        json.put("app", "DroidDeck Android");
                        json.put("version", "2.9.0");
                        json.put("manufacturer", Build.MANUFACTURER != null ? Build.MANUFACTURER : "");
                        json.put("model", Build.MODEL != null ? Build.MODEL : "");
                        json.put("android", Build.VERSION.RELEASE != null ? Build.VERSION.RELEASE : "");
                        json.put("sdk", Build.VERSION.SDK_INT);
                        json.put("kernel", System.getProperty("os.version", ""));
                        json.put("ip", MainActivity.getLocalIpAddress());

                        byte[] payload = json.toString().getBytes(StandardCharsets.UTF_8);
                        String header = "HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nAccess-Control-Allow-Origin: *\r\nContent-Length: "
                                + payload.length + "\r\nConnection: close\r\n\r\n";
                        OutputStream out = client.getOutputStream();
                        out.write(header.getBytes(StandardCharsets.UTF_8));
                        out.write(payload);
                        out.flush();
                    } catch (Exception ignored) { }
                }
            } catch (Exception ignored) {
                isRunning = false;
            }
        }, "DroidDeck-LAN");
        serverThread.start();
    }

    @Override
    public void onDestroy() {
        isRunning = false;
        try { if (serverSocket != null) serverSocket.close(); } catch (Exception ignored) { }
        if (serverThread != null) serverThread.interrupt();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
            stopForeground(STOP_FOREGROUND_REMOVE);
        } else {
            stopForeground(true);
        }
        super.onDestroy();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }
}
