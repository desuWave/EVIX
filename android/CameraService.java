package org.evix.android;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.graphics.ImageFormat;
import android.hardware.camera2.*;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.media.*;
import android.os.*;
import android.util.Size;
import android.view.Surface;

import java.util.Collections;

public final class CameraService extends Service {

    private static String state = "IDLE";
    private static String error = "NONE";
    private static String cameraId = "-";

    private static long frames;
    private static long backgroundFrames;
    private static long lastFrame;

    private static int width;
    private static int height;
    private static int fps;
    private static int orientation;

    private CameraDevice device;
    private CameraCaptureSession session;
    private ImageReader reader;

    private boolean running;
    private boolean stopping;

    private final Handler handler =
        new Handler(Looper.getMainLooper());

    static boolean active() {
        return state.equals("STARTING") ||
               state.equals("CAPTURING");
    }

    static String status() {
        return "EV_CAMERA_STATE=" + state +
            "\nEV_CAMERA_ID=" + cameraId +
            "\nEV_CAMERA_FRAMES=" + frames +
            "\nEV_CAMERA_BACKGROUND_FRAMES=" +
                backgroundFrames +
            "\nEV_CAMERA_RESOLUTION=" + width + "x" + height +
            "\nEV_CAMERA_SAMPLE_FPS_LIMIT=" + fps +
            "\nEV_CAMERA_SENSOR_ORIENTATION=" + orientation +
            "\nEV_CAMERA_FORMAT=YUV_420_888" +
            "\nEV_CAMERA_LAST_FRAME_AGE_MS=" +
                (lastFrame == 0 ? -1 :
                    SystemClock.elapsedRealtime() -
                    lastFrame) +
            "\nEV_CAMERA_ACTIVITY_VISIBLE=" +
                VisionService.activityVisible +
            "\nEV_CAMERA_STORAGE=NONE" +
            "\nEV_CAMERA_TRANSPORT=IN_PROCESS" +
            "\nEV_CAMERA_ERROR=" + error;
    }

    static final class DeviceCallback
        extends CameraDevice.StateCallback {

        final CameraService owner;

        DeviceCallback(CameraService owner) {
            this.owner = owner;
        }

        @Override
        public void onOpened(CameraDevice camera) {
            owner.opened(camera);
        }

        @Override
        public void onDisconnected(CameraDevice camera) {
            camera.close();
            if (!owner.stopping)
                owner.fail("CAMERA_DISCONNECTED");
        }

        @Override
        public void onError(CameraDevice camera, int code) {
            camera.close();
            if (!owner.stopping)
                owner.fail("CAMERA_DEVICE_ERROR_" + code);
        }
    }

    static final class SessionCallback
        extends CameraCaptureSession.StateCallback {

        final CameraService owner;

        SessionCallback(CameraService owner) {
            this.owner = owner;
        }

        @Override
        public void onConfigured(CameraCaptureSession value) {
            owner.configured(value);
        }

        @Override
        public void onConfigureFailed(CameraCaptureSession value) {
            value.close();

            if (!owner.stopping)
                owner.fail("CAPTURE_SESSION_FAILED");
        }
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    @Override
    public int onStartCommand(
        Intent intent, int flags, int id) {

        if (intent == null ||
            "STOP".equals(intent.getAction())) {

            stopCapture();
            return START_NOT_STICKY;
        }

        if (running || stopping)
            return START_NOT_STICKY;

        running = true;
        state = "STARTING";
        error = "NONE";

        frames = backgroundFrames = lastFrame = 0;
        orientation = 0;

        cameraId = intent.getStringExtra("camera");
        width = intent.getIntExtra("width", 320);
        height = intent.getIntExtra("height", 240);
        fps = intent.getIntExtra("fps", 5);

        try {
            NotificationManager nm =
                getSystemService(NotificationManager.class);

            nm.createNotificationChannel(
                new NotificationChannel(
                    "evix_camera",
                    "EVI Vision Camera",
                    NotificationManager.IMPORTANCE_LOW));

            PendingIntent stop = PendingIntent.getService(
                this, 992,
                new Intent(this, CameraService.class)
                    .setAction("STOP"),
                PendingIntent.FLAG_IMMUTABLE);

            Notification notification =
                new Notification.Builder(this, "evix_camera")
                    .setContentTitle("EVIX - Physical Camera")
                    .setContentText("Camera sensor active")
                    .setSmallIcon(android.R.drawable.ic_menu_camera)
                    .setOngoing(true)
                    .addAction(
                        android.R.drawable.ic_menu_close_clear_cancel,
                        "Stop", stop)
                    .build();

            if (Build.VERSION.SDK_INT >= 30) {
                startForeground(
                    992, notification,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_CAMERA);
            } else {
                startForeground(992, notification);
            }

            if (cameraId == null ||
                width <= 0 || height <= 0 ||
                width > 4096 || height > 4096 ||
                (long)width * height > 12582912L ||
                fps < 1 || fps > 30) {

                throw new IllegalArgumentException(
                    "Invalid camera configuration");
            }

            if (checkSelfPermission(
                    android.Manifest.permission.CAMERA) !=
                    android.content.pm.PackageManager
                        .PERMISSION_GRANTED) {

                throw new SecurityException(
                    "Camera permission missing");
            }

            CameraManager manager =
                getSystemService(CameraManager.class);

            CameraCharacteristics c =
                manager.getCameraCharacteristics(cameraId);

            Integer angle = c.get(
                CameraCharacteristics.SENSOR_ORIENTATION);

            orientation = angle == null ? 0 : angle;

            StreamConfigurationMap map = c.get(
                CameraCharacteristics
                    .SCALER_STREAM_CONFIGURATION_MAP);

            boolean supported = false;

            if (map != null) {
                Size[] sizes = map.getOutputSizes(
                    ImageFormat.YUV_420_888);

                if (sizes != null) {
                    for (Size size : sizes) {
                        if (size.getWidth() == width &&
                            size.getHeight() == height) {

                            supported = true;
                            break;
                        }
                    }
                }
            }

            if (!supported)
                throw new IllegalArgumentException(
                    "Unsupported YUV resolution");

            reader = ImageReader.newInstance(
                width, height,
                ImageFormat.YUV_420_888, 2);

            reader.setOnImageAvailableListener(
                this::receive, handler);

            manager.openCamera(
                cameraId,
                new DeviceCallback(this),
                handler);

        } catch (Exception ex) {
            fail(ex.toString());
        }

        return START_NOT_STICKY;
    }

    void opened(CameraDevice camera) {

        if (stopping || !running) {
            camera.close();
            return;
        }

        device = camera;

        try {
            camera.createCaptureSession(
                Collections.singletonList(
                    reader.getSurface()),
                new SessionCallback(this),
                handler);

        } catch (Exception ex) {
            fail(ex.toString());
        }
    }

    void configured(CameraCaptureSession value) {

        if (stopping || !running) {
            value.close();
            return;
        }

        session = value;

        try {
            Surface target = reader.getSurface();

            CaptureRequest.Builder request =
                device.createCaptureRequest(
                    CameraDevice.TEMPLATE_PREVIEW);

            request.addTarget(target);

            session.setRepeatingRequest(
                request.build(), null, handler);

            state = "CAPTURING";

        } catch (Exception ex) {
            fail(ex.toString());
        }
    }

    private void receive(ImageReader source) {

        if (stopping || source != reader)
            return;

        try (Image image = source.acquireLatestImage()) {

            if (image == null ||
                !state.equals("CAPTURING"))
                return;

            long now = SystemClock.elapsedRealtime();

            if (lastFrame != 0 &&
                now - lastFrame < (1000L + fps - 1) / fps)
                return;

            Image.Plane[] planes = image.getPlanes();

            if (planes.length != 3 ||
                !planes[0].getBuffer().hasRemaining())
                return;

            frames++;
            lastFrame = now;

            if (!VisionService.activityVisible)
                backgroundFrames++;

            // Diagnostic sample only.
            // No images saved or transmitted.

        } catch (Exception ex) {
            fail(ex.toString());
        }
    }

    void fail(String message) {
        error = message;
        state = "ERROR";
        stopCapture();
    }

    void stopCapture() {

        if (stopping)
            return;

        stopping = true;
        running = false;

        if (session != null) {
            try {
                session.stopRepeating();
            } catch (Exception ignored) {}

            session.close();
            session = null;
        }

        if (device != null) {
            device.close();
            device = null;
        }

        if (reader != null) {
            reader.close();
            reader = null;
        }

        if (!state.equals("ERROR"))
            state = "STOPPED";

        stopForeground(true);
        stopSelf();
    }

    @Override
    public void onDestroy() {
        stopCapture();
        super.onDestroy();
    }
}
