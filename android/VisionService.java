package org.evix.android;

import android.app.*;
import android.content.*;
import android.content.pm.ServiceInfo;
import android.graphics.PixelFormat;
import android.hardware.display.*;
import android.media.*;
import android.media.projection.*;
import android.os.*;
import android.util.DisplayMetrics;
import android.view.WindowManager;

public final class VisionService extends Service {

    static boolean activityVisible;

    private static String state = "IDLE";
    private static String error = "NONE";

    private static long frames;
    private static long backgroundFrames;
    private static long lastFrame;

    private static int width;
    private static int height;

    private MediaProjection projection;
    private VirtualDisplay display;
    private ImageReader reader;

    private boolean running;
    private boolean stopping;

    private final Handler handler =
        new Handler(Looper.getMainLooper());

    static final class ProjectionCallback
        extends MediaProjection.Callback {

        private final VisionService owner;

        ProjectionCallback(VisionService owner) {
            this.owner = owner;
        }

        @Override
        public void onStop() {
            owner.stopCapture();
        }

        @Override
        public void onCapturedContentResize(int w, int h) {
            try {
                owner.resizeCapture(w, h);
            } catch (Exception ex) {
                owner.fail(ex);
            }
        }
    }

    static boolean active() {
        return state.equals("STARTING") ||
               state.equals("CAPTURING");
    }

    static String status() {
        return "EV_STATE=" + state +
            "\nEV_FRAMES=" + frames +
            "\nEV_BACKGROUND_FRAMES=" +
                backgroundFrames +
            "\nEV_RESOLUTION=" + width + "x" + height +
            "\nEV_ACTIVITY_VISIBLE=" + activityVisible +
            "\nEV_LAST_FRAME_AGE_MS=" +
                (lastFrame == 0 ? -1 :
                    SystemClock.elapsedRealtime() -
                    lastFrame) +
            "\nEV_TRANSPORT=IN_PROCESS" +
            "\nEV_FRAME_STORAGE=NONE" +
            "\nEV_ERROR=" + error;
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

        state = "STARTING";
        error = "NONE";

        frames = backgroundFrames = lastFrame = 0;
        width = height = 0;

        try {
            NotificationManager nm =
                getSystemService(NotificationManager.class);

            nm.createNotificationChannel(
                new NotificationChannel(
                    "evix_vision", "EVI Vision",
                    NotificationManager.IMPORTANCE_LOW));

            PendingIntent stop = PendingIntent.getService(
                this, 989,
                new Intent(this, VisionService.class)
                    .setAction("STOP"),
                PendingIntent.FLAG_IMMUTABLE);

            Notification notification =
                new Notification.Builder(this, "evix_vision")
                    .setContentTitle("EVIX - EVI Vision")
                    .setContentText("Screen capture is active")
                    .setSmallIcon(android.R.drawable.ic_menu_camera)
                    .setOngoing(true)
                    .addAction(
                        android.R.drawable.ic_menu_close_clear_cancel,
                        "Stop", stop)
                    .build();

            if (Build.VERSION.SDK_INT >= 29) {
                startForeground(
                    989, notification,
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
            } else {
                startForeground(989, notification);
            }

            Intent data = intent.getParcelableExtra("data");

            if (data == null)
                throw new IllegalStateException("Missing consent");

            MediaProjectionManager manager =
                getSystemService(MediaProjectionManager.class);

            projection = manager.getMediaProjection(
                intent.getIntExtra("result", 0), data);

            if (projection == null)
                throw new IllegalStateException("Projection unavailable");

            projection.registerCallback(
                new ProjectionCallback(this), handler);

            DisplayMetrics metrics = new DisplayMetrics();

            getSystemService(WindowManager.class)
                .getDefaultDisplay().getRealMetrics(metrics);

            int[] size = scaledSize(
                metrics.widthPixels, metrics.heightPixels);

            reader = createReader(size[0], size[1]);

            display = projection.createVirtualDisplay(
                "EVI Vision",
                size[0], size[1], metrics.densityDpi,
                DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                reader.getSurface(), null, handler);

            if (display == null)
                throw new IllegalStateException("Display unavailable");

            running = true;
            state = "CAPTURING";

        } catch (Exception ex) {
            fail(ex);
        }

        return START_NOT_STICKY;
    }

    private int[] scaledSize(int w, int h) {

        if (w <= 0 || h <= 0)
            throw new IllegalArgumentException("Invalid dimensions");

        double scale = Math.min(1.0, 480.0 / Math.max(w, h));

        return new int[] {
            Math.max(1, (int)(w * scale)),
            Math.max(1, (int)(h * scale))
        };
    }

    private ImageReader createReader(int w, int h) {

        ImageReader result = ImageReader.newInstance(
            w, h, PixelFormat.RGBA_8888, 2);

        result.setOnImageAvailableListener(
            this::receive, handler);

        return result;
    }

    void resizeCapture(int w, int h) {

        if (!running || display == null)
            return;

        int[] size = scaledSize(w, h);

        if (reader.getWidth() == size[0] &&
            reader.getHeight() == size[1])
            return;

        ImageReader previous = reader;
        ImageReader next = createReader(size[0], size[1]);

        try {
            display.resize(
                size[0], size[1],
                getResources().getDisplayMetrics().densityDpi);

            display.setSurface(next.getSurface());

            reader = next;
            previous.close();

        } catch (RuntimeException ex) {
            next.close();
            throw ex;
        }
    }

    private void receive(ImageReader source) {

        if (source != reader)
            return;

        try (Image image = source.acquireLatestImage()) {

            if (image == null || !running)
                return;

            long now = SystemClock.elapsedRealtime();

            if (lastFrame != 0 && now - lastFrame < 200)
                return;

            Image.Plane[] planes = image.getPlanes();

            if (planes.length == 0 ||
                !planes[0].getBuffer().hasRemaining())
                return;

            width = image.getWidth();
            height = image.getHeight();

            frames++;
            lastFrame = now;

            if (!activityVisible)
                backgroundFrames++;

            // Diagnostic capture only.
            // No images saved or transmitted.

        } catch (Exception ex) {
            fail(ex);
        }
    }

    void fail(Exception ex) {
        error = ex.getClass().getSimpleName() +
            ": " + ex.getMessage();

        state = "ERROR";
        stopCapture();
    }

    void stopCapture() {

        if (stopping)
            return;

        stopping = true;
        running = false;

        if (display != null) {
            display.release();
            display = null;
        }

        if (reader != null) {
            reader.close();
            reader = null;
        }

        if (projection != null) {
            MediaProjection previous = projection;
            projection = null;
            previous.stop();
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
