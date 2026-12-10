package org.evix.android;

import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;

import android.net.LocalServerSocket;
import android.net.LocalSocket;
import android.net.LocalSocketAddress;

import android.os.Handler;
import android.os.Looper;

import java.io.DataInputStream;
import java.io.File;
import java.io.IOException;

import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.charset.CodingErrorAction;

import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;

final class ClipboardBridge
    implements Runnable, AutoCloseable {

    private static final int MAGIC = 0x45435031;
    private static final int LIMIT = 262144;

    private final MainActivity activity;

    private final Handler main =
        new Handler(Looper.getMainLooper());

    private final File endpoint;

    private final LocalSocket listener;

    private final LocalServerSocket server;

    private volatile boolean closed;

    private volatile LocalSocket active;

    ClipboardBridge(MainActivity activity)
        throws IOException {

        this.activity = activity;

        File directory =
            new File(activity.getCacheDir(), "ecp");

        if (!directory.isDirectory() &&
            !directory.mkdirs()) {

            throw new IOException(
                "Cannot create ECP directory");
        }

        endpoint =
            new File(directory, "clipboard.sock");

        if (endpoint.exists() && !endpoint.delete())
            throw new IOException(
                "Cannot remove stale ECP socket");

        listener = new LocalSocket();

        try {

            listener.bind(
                new LocalSocketAddress(
                    endpoint.getAbsolutePath(),
                    LocalSocketAddress.Namespace.FILESYSTEM));

            server = new LocalServerSocket(
                listener.getFileDescriptor());

        }
        catch (IOException ex) {

            listener.close();
            endpoint.delete();

            throw ex;
        }
    }

    String endpoint() {
        return endpoint.getAbsolutePath();
    }

    @Override
    public void run() {

        try {

            while (!closed) {

                try (LocalSocket client =
                        server.accept()) {

                    active = client;

                    if (closed)
                        break;

                    try {

                        client.setSoTimeout(10000);

                        handle(client);
                    }
                    catch (Exception ex) {

                        try {
                            client.getOutputStream()
                                .write(1);
                        }
                        catch (IOException ignored) {
                        }
                    }
                    finally {
                        active = null;
                    }
                }
            }
        }
        catch (IOException ex) {

            if (!closed)
                android.util.Log.w(
                    "EVIX-ECP",
                    "Clipboard server stopped", ex);

        }
        finally {
            close();
        }
    }

    private void handle(LocalSocket client)
        throws Exception {

        if (client.getPeerCredentials().getUid() !=
            android.os.Process.myUid()) {

            throw new IOException(
                "Invalid clipboard sender");
        }

        DataInputStream input =
            new DataInputStream(
                client.getInputStream());

        if (input.readInt() != MAGIC)
            throw new IOException(
                "Invalid ECP protocol");

        int length = input.readInt();

        if (length < 0 || length > LIMIT)
            throw new IOException(
                "Invalid ECP payload size");

        byte[] data = new byte[length];

        input.readFully(data);

        String text = StandardCharsets.UTF_8
            .newDecoder()
            .onMalformedInput(
                CodingErrorAction.REPORT)
            .onUnmappableCharacter(
                CodingErrorAction.REPORT)
            .decode(ByteBuffer.wrap(data))
            .toString();

        ClipboardRequest request =
            new ClipboardRequest(this, text);

        if (!main.post(request))
            throw new IOException(
                "Clipboard UI unavailable");

        if (!request.finished.await(
                5, TimeUnit.SECONDS)) {

            request.cancel();

            throw new IOException(
                "Clipboard request timed out");
        }

        client.getOutputStream().write(
            request.result.get());

        client.getOutputStream().flush();
    }

    private static final class ClipboardRequest
        implements Runnable {

        private final ClipboardBridge bridge;
        private final String text;

        private boolean cancelled;

        final CountDownLatch finished =
            new CountDownLatch(1);

        final AtomicInteger result =
            new AtomicInteger(1);

        ClipboardRequest(
            ClipboardBridge bridge,
            String text
        ) {
            this.bridge = bridge;
            this.text = text;
        }

        synchronized void cancel() {
            cancelled = true;
        }

        @Override
        public synchronized void run() {

            try {

                MainActivity activity =
                    bridge.activity;

                if (cancelled ||
                    bridge.closed ||
                    activity.isDestroyed() ||
                    activity.isFinishing() ||
                    !activity.hasWindowFocus()) {

                    return;
                }

                ClipboardManager clipboard =
                    (ClipboardManager)
                        activity.getSystemService(
                            Context.CLIPBOARD_SERVICE);

                if (clipboard == null)
                    return;

                clipboard.setPrimaryClip(
                    ClipData.newPlainText(
                        "EVIX ECP", text));

                result.set(0);
            }
            catch (RuntimeException ex) {

                result.set(1);
            }
            finally {

                finished.countDown();
            }
        }
    }

    @Override
    public synchronized void close() {

        if (closed)
            return;

        closed = true;

        LocalSocket client = active;

        if (client != null) {
            try {
                client.close();
            }
            catch (IOException ignored) {
            }
        }

        try {
            server.close();
        }
        catch (IOException ignored) {
        }

        try {
            listener.close();
        }
        catch (IOException ignored) {
        }

        endpoint.delete();
    }
}
