package org.evix.android;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.ProgressDialog;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.widget.EditText;
import android.widget.Toast;

import java.io.*;
import java.nio.file.*;
import java.nio.file.attribute.BasicFileAttributes;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Locale;
import java.util.zip.ZipEntry;
import java.util.zip.ZipFile;
import java.util.zip.ZipOutputStream;

public final class SafExport extends Activity {

    private static final int REQUEST = 993;
    private static final int BUFFER = 65536;
    private static final int MAX_FILES = 100000;

    private static final long MAX_BYTES =
        8L * 1024 * 1024 * 1024;

    private File snapshot;
    private File home;
    private String sourceHash;
    private String suggestedName;

    private long exportedBytes;
    private int exportedFiles;

    private static final String SKIP_MANIFEST =
        ".evix-export-skipped.tsv";

    private final StringBuilder skipped =
        new StringBuilder();

    private int skippedFifos;
    private int skippedSockets;
    private int manifestBytes;

    private boolean archiveHome;


    private boolean acquired;
    private boolean working;

    private ProgressDialog progress;

    public static void launch(
        Activity activity, String mode
    ) {
        Intent intent =
            new Intent(activity, SafExport.class);

        intent.putExtra("mode", mode);

        activity.startActivity(intent);
    }

    public static String help() {

        return "EVIX SAF EXPORT\n" +
            "export - select a HOME file by relative path\n" +
            "export home - archive HOME contents\n" +
            "export knowledge - archive EVI knowledge\n" +
            "export help - show this help\n" +
            "Destination: Android document picker\n" +
            "Source files are never modified.\n" +
            "HOME export skips FIFO and Unix sockets.\n" +
            "Skipped objects are recorded in the archive.\n" +
            "Symbolic links and unknown objects are rejected.\n" +
            "Close Core Session before exporting.";
    }

    @Override
    public void onCreate(Bundle state) {

        super.onCreate(state);

        acquired = RuntimeProcess.acquire();

        if (!acquired) {
            fail("EVIX runtime is busy");
            return;
        }

        home = new File(getFilesDir(), "home");

        if (state != null) {
            fail("Export interrupted; restart export");
            return;
        }

        String mode =
            getIntent().getStringExtra("mode");

        if ("home".equals(mode)) {

            prepare(home, true, "evix-home.zip");

        } else if ("knowledge".equals(mode)) {

            prepare(
                new File(home, "evi/knowledge"),
                true,
                "evix-knowledge.zip");

        } else if ("file".equals(mode)) {

            selectFile();

        } else {

            fail("Unknown export mode");
        }
    }

    private void selectFile() {

        EditText path = new EditText(this);

        path.setSingleLine(true);
        path.setHint("evi/knowledge/evix-environment.json");

        new AlertDialog.Builder(this)
            .setTitle("Export HOME file")
            .setMessage("Enter a path relative to EVIX HOME.")
            .setView(path)
            .setPositiveButton("Export", (dialog, which) -> {

                try {

                    File file = resolve(
                        path.getText().toString());

                    prepare(file, false, file.getName());

                } catch (Exception ex) {

                    fail(ex.getMessage());
                }
            })
            .setNegativeButton("Cancel",
                (dialog, which) -> finish())
            .setOnCancelListener(dialog -> finish())
            .show();
    }

    private File resolve(String relative)
        throws IOException {

        if (relative == null ||
            relative.isEmpty() ||
            relative.startsWith("/") ||
            relative.indexOf('\\') >= 0 ||
            relative.indexOf('\0') >= 0)
            throw new IOException("Invalid HOME path");

        File current = home;

        for (String part : relative.split("/", -1)) {

            if (part.isEmpty() ||
                part.equals(".") ||
                part.equals(".."))
                throw new IOException("Unsafe HOME path");

            current = new File(current, part);

            if (Files.isSymbolicLink(current.toPath()))
                throw new IOException("Symbolic link rejected");
        }

        requireInsideHome(current);

        return current;
    }

    private void requireInsideHome(File file)
        throws IOException {

        String base = home.getCanonicalPath();

        String actual = file.getCanonicalPath();

        if (!actual.equals(base) &&
            !actual.startsWith(base + File.separator))
            throw new IOException("Outside EVIX HOME");

        Path current = file.toPath();

        while (current != null) {

            if (Files.isSymbolicLink(current))
                throw new IOException(
                    "Symbolic link rejected: " + current);

            if (current.equals(home.toPath()))
                return;

            current = current.getParent();
        }

        throw new IOException("Invalid source ancestry");
    }

    private static String hex(byte[] data) {

        StringBuilder result = new StringBuilder();

        for (byte value : data)
            result.append(String.format(
                Locale.ROOT, "%02x", value & 255));

        return result.toString();
    }

    private static String hash(File file)
        throws Exception {

        MessageDigest digest =
            MessageDigest.getInstance("SHA-256");

        byte[] buffer = new byte[BUFFER];

        try (InputStream input =
                new FileInputStream(file)) {

            int n;

            while ((n = input.read(buffer)) != -1) {

                if (n == 0)
                    throw new IOException("No read progress");

                digest.update(buffer, 0, n);
            }
        }

        return hex(digest.digest());
    }

    private void copySource(
        File source,
        OutputStream output
    ) throws Exception {

        requireInsideHome(source);

        Path path = source.toPath();

        BasicFileAttributes before =
            Files.readAttributes(
                path,
                BasicFileAttributes.class,
                LinkOption.NOFOLLOW_LINKS);

        if (!before.isRegularFile())
            throw new IOException("Not a regular file: " + source);

        if (exportedFiles >= MAX_FILES)
            throw new IOException("File limit exceeded");

        if (before.size() > MAX_BYTES - exportedBytes)
            throw new IOException("Export size limit exceeded");

        byte[] buffer = new byte[BUFFER];
        long total = 0;

        try (InputStream input =
                Files.newInputStream(
                    path, LinkOption.NOFOLLOW_LINKS)) {

            int n;

            while ((n = input.read(buffer)) != -1) {

                if (n == 0 ||
                    n > MAX_BYTES - exportedBytes - total)
                    throw new IOException(
                        "Invalid export stream");

                output.write(buffer, 0, n);

                total += n;
            }
        }

        BasicFileAttributes after =
            Files.readAttributes(
                path,
                BasicFileAttributes.class,
                LinkOption.NOFOLLOW_LINKS);

        if (!after.isRegularFile() ||
            total != before.size() ||
            after.size() != before.size() ||
            !after.lastModifiedTime().equals(
                before.lastModifiedTime()) ||
            !java.util.Objects.equals(
                before.fileKey(), after.fileKey()))
            throw new IOException(
                "Source changed during export");

        exportedBytes += total;
        exportedFiles++;
    }

    private boolean skipSpecial(
        File entry,
        String relative
    ) throws Exception {

        requireInsideHome(entry);

        int mode = android.system.Os.lstat(
            entry.getAbsolutePath()).st_mode;

        if (android.system.OsConstants.S_ISREG(mode) ||
            android.system.OsConstants.S_ISDIR(mode))
            return false;

        String type;

        if (android.system.OsConstants.S_ISFIFO(mode)) {

            type = "FIFO";

            if (!archiveHome)
                throw new IOException(
                    "FIFO rejected: " + relative);

            skippedFifos++;

        } else if (
            android.system.OsConstants.S_ISSOCK(mode)) {

            type = "SOCKET";

            if (!archiveHome)
                throw new IOException(
                    "Socket rejected: " + relative);

            skippedSockets++;

        } else {

            throw new IOException(
                "Unsupported filesystem object: " +
                relative);
        }

        if (skippedFifos + skippedSockets > MAX_FILES)
            throw new IOException(
                "Special file inventory limit exceeded");

        skipped.append(type)
            .append('\t')
            .append(relative)
            .append('\n');

        return true;
    }

    private void writeSkipManifest(
        ZipOutputStream zip
    ) throws IOException {

        if (skipped.length() == 0)
            return;

        byte[] bytes = (
            "EVIX_EXPORT_SKIPPED_V1\n" +
            "TYPE\tPATH\n" +
            skipped.toString()
        ).getBytes(
            java.nio.charset.StandardCharsets.UTF_8);

        manifestBytes = bytes.length;

        zip.putNextEntry(
            new ZipEntry(SKIP_MANIFEST));

        zip.write(bytes);
        zip.closeEntry();
    }

    private void archive(
        File directory,
        String prefix,
        ZipOutputStream zip,
        int depth
    ) throws Exception {

        if (depth > 64)
            throw new IOException("Directory depth limit");

        requireInsideHome(directory);

        if (!Files.isDirectory(
                directory.toPath(),
                LinkOption.NOFOLLOW_LINKS))
            throw new IOException(
                "Invalid export directory");

        File[] entries = directory.listFiles();

        if (entries == null)
            throw new IOException(
                "Cannot enumerate directory");

        ArrayList<File> ordered = new ArrayList<>();

        Collections.addAll(ordered, entries);

        Collections.sort(
            ordered,
            (a, b) -> a.getName().compareTo(b.getName()));

        for (File entry : ordered) {

            requireInsideHome(entry);

            String name = entry.getName();

            if (name.indexOf('\\') >= 0 ||
                name.indexOf('\n') >= 0 ||
                name.indexOf('\r') >= 0)
                throw new IOException(
                    "Unsupported archive filename");

            String relative = prefix + name;

            if (relative.equals(SKIP_MANIFEST))
                throw new IOException(
                    "Reserved export manifest path exists");

            if (relative.indexOf('\t') >= 0)
                throw new IOException(
                    "Unsupported tab in archive path");

            if (skipSpecial(entry, relative))
                continue;


            if (Files.isDirectory(
                    entry.toPath(),
                    LinkOption.NOFOLLOW_LINKS)) {

                zip.putNextEntry(
                    new ZipEntry(relative + "/"));

                zip.closeEntry();

                archive(
                    entry,
                    relative + "/",
                    zip,
                    depth + 1);

            } else {

                zip.putNextEntry(
                    new ZipEntry(relative));

                copySource(entry, zip);

                zip.closeEntry();
            }
        }
    }

    private void verifyZip(File file)
        throws Exception {

        int count = 0;
        long total = 0;

        byte[] buffer = new byte[BUFFER];

        try (ZipFile zip = new ZipFile(file)) {

            java.util.Enumeration<? extends ZipEntry>
                entries = zip.entries();

            while (entries.hasMoreElements()) {

                ZipEntry entry = entries.nextElement();

                if (entry.isDirectory())
                    continue;

                java.util.zip.CRC32 crc =
                    new java.util.zip.CRC32();

                long length = 0;

                try (InputStream input =
                        zip.getInputStream(entry)) {

                    int n;

                    while ((n = input.read(buffer)) != -1) {

                        if (n == 0 ||
                            n > MAX_BYTES - total)
                            throw new IOException(
                                "Invalid ZIP verification stream");

                        crc.update(buffer, 0, n);

                        length += n;
                        total += n;
                    }
                }

                if (length != entry.getSize() ||
                    crc.getValue() != entry.getCrc())
                    throw new IOException(
                        "ZIP entry integrity failure");

                count++;
            }
        }

        if (count != exportedFiles +
                (manifestBytes == 0 ? 0 : 1) ||
            total != exportedBytes + manifestBytes)
            throw new IOException(
                "ZIP inventory mismatch");
    }

    private void beginWork(String message) {

        working = true;

        progress = new ProgressDialog(this);

        progress.setMessage(message);
        progress.setCancelable(false);
        progress.show();
    }

    private void endWork() {

        working = false;

        if (progress != null) {

            progress.dismiss();
            progress = null;
        }
    }

    private void prepare(
        File source,
        boolean zipMode,
        String name
    ) {

        suggestedName = name;
        archiveHome = zipMode && source.equals(home);

        beginWork("Preparing EVIX export...");

        new Thread(() -> {

            try {

                requireInsideHome(source);

                snapshot = File.createTempFile(
                    "evix-export-", ".part", getCacheDir());

                try (FileOutputStream output =
                        new FileOutputStream(snapshot)) {

                    if (zipMode) {

                        ZipOutputStream zip =
                            new ZipOutputStream(output);

                        try {

                            archive(source, "", zip, 0);
                            writeSkipManifest(zip);

                            zip.finish();
                            zip.flush();

                            output.getFD().sync();

                        } finally {

                            zip.close();
                        }

                    } else {

                        copySource(source, output);

                        output.flush();
                        output.getFD().sync();
                    }
                }

                if (zipMode)
                    verifyZip(snapshot);

                sourceHash = hash(snapshot);

                runOnUiThread(() -> {

                    endWork();

                    Intent intent =
                        new Intent(
                            Intent.ACTION_CREATE_DOCUMENT);

                    intent.addCategory(
                        Intent.CATEGORY_OPENABLE);

                    intent.setType(
                        zipMode
                            ? "application/zip"
                            : "application/octet-stream");

                    intent.putExtra(
                        Intent.EXTRA_TITLE, suggestedName);

                    intent.addFlags(
                        Intent.FLAG_GRANT_READ_URI_PERMISSION |
                        Intent.FLAG_GRANT_WRITE_URI_PERMISSION);

                    try {

                        startActivityForResult(
                            intent, REQUEST);

                    } catch (Exception ex) {

                        fail(ex.getMessage());
                    }
                });

            } catch (Exception ex) {

                runOnUiThread(() -> {

                    endWork();
                    fail(ex.getMessage());
                });
            }

        }, "EVIX-SAF-Export").start();
    }

    @Override
    protected void onActivityResult(
        int request,
        int result,
        Intent data
    ) {

        super.onActivityResult(request, result, data);

        if (request != REQUEST)
            return;

        if (result != RESULT_OK ||
            data == null ||
            data.getData() == null) {

            finish();
            return;
        }

        Uri uri = data.getData();

        if (!"content".equals(uri.getScheme()) ||
            snapshot == null ||
            !snapshot.isFile()) {

            fail("Invalid export destination");
            return;
        }

        beginWork("Writing and verifying document...");

        new Thread(() -> {

            try {

                byte[] buffer = new byte[BUFFER];

                long written = 0;

                try (
                    InputStream input =
                        new FileInputStream(snapshot);

                    OutputStream output =
                        getContentResolver()
                            .openOutputStream(uri, "wt")
                ) {

                    if (output == null)
                        throw new IOException(
                            "Cannot open output document");

                    int n;

                    while ((n = input.read(buffer)) != -1) {

                        if (n == 0)
                            throw new IOException(
                                "No export progress");

                        output.write(buffer, 0, n);
                        written += n;
                    }

                    output.flush();
                }

                MessageDigest digest =
                    MessageDigest.getInstance("SHA-256");

                long read = 0;

                try (InputStream input =
                        getContentResolver()
                            .openInputStream(uri)) {

                    if (input == null)
                        throw new IOException(
                            "Cannot verify saved document");

                    int n;

                    while ((n = input.read(buffer)) != -1) {

                        if (n == 0 ||
                            n > written - read)
                            throw new IOException(
                                "Invalid verification stream");

                        digest.update(buffer, 0, n);
                        read += n;
                    }
                }

                if (written != snapshot.length() ||
                    read != written ||
                    !sourceHash.equals(hex(digest.digest())))
                    throw new IOException(
                        "Export integrity verification failed");

                final long archiveBytes = written;

                runOnUiThread(() -> {

                    endWork();

                    String report =
                        "SAF_EXPORT=PASS\n" +
                        "FILES=" + exportedFiles + "\n" +
                        "SOURCE_BYTES=" + exportedBytes + "\n" +
                        "EXPORTED_BYTES=" + archiveBytes + "\n" +
                        "SHA256=" + sourceHash + "\n" +
                        "SKIPPED_FIFOS=" + skippedFifos + "\n" +
                        "SKIPPED_SOCKETS=" + skippedSockets + "\n" +
                        "SKIPPED_OBJECTS=" +
                            (skippedFifos + skippedSockets) + "\n" +
                        "SKIP_MANIFEST=" +
                            (manifestBytes == 0
                                ? "NONE" : SKIP_MANIFEST) + "\n" +
                        "DESTINATION_VERIFIED=PASS";

                    new AlertDialog.Builder(this)
                        .setTitle("EVIX Export")
                        .setMessage(report)
                        .setPositiveButton(
                            "OK", (d, w) -> finish())
                        .setOnCancelListener(
                            d -> finish())
                        .show();
                });

            } catch (Exception ex) {

                runOnUiThread(() -> {

                    endWork();

                    fail(
                        "Output may be incomplete: " +
                        ex.getMessage());
                });
            }

        }, "EVIX-SAF-Write").start();
    }

    private void fail(String message) {

        Toast.makeText(
            this,
            "SAF_EXPORT=FAIL",
            Toast.LENGTH_LONG).show();

        new AlertDialog.Builder(this)
            .setTitle("EVIX Export Error")
            .setMessage(message)
            .setPositiveButton(
                "OK", (d, w) -> finish())
            .setOnCancelListener(
                d -> finish())
            .show();
    }

    @Override
    public void onBackPressed() {

        if (!working)
            super.onBackPressed();
    }

    @Override
    protected void onDestroy() {

        if (!working) {

            if (snapshot != null)
                snapshot.delete();

            if (acquired) {

                RuntimeProcess.release();
                acquired = false;
            }
        }

        super.onDestroy();
    }
}
