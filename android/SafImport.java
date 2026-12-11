package org.evix.android;

import android.content.ContentResolver;
import android.content.Context;
import android.content.Intent;
import android.content.ClipData;
import android.database.Cursor;
import android.net.Uri;
import android.provider.OpenableColumns;
import android.system.Os;
import android.system.OsConstants;
import android.system.ErrnoException;

import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.io.FileOutputStream;
import java.io.FileInputStream;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.Locale;

final class SafImport {

    static final int REQUEST = 992;

    private static final int BUFFER_SIZE =
        65536;

    private static final long FILE_LIMIT =
        1073741824L;

    private static final int SELECTION_LIMIT =
        32;

    private static final int LIST_LIMIT =
        128;

    private SafImport() {}

    static Intent picker() {

        Intent intent = new Intent(
            Intent.ACTION_OPEN_DOCUMENT);

        intent.addCategory(
            Intent.CATEGORY_OPENABLE);

        intent.setType("*/*");

        intent.putExtra(
            Intent.EXTRA_ALLOW_MULTIPLE, true);

        intent.addFlags(
            Intent.FLAG_GRANT_READ_URI_PERMISSION);

        return intent;
    }

    static String help() {

        return "EVIX SAF IMPORT\n" +
            "import - select files\n" +
            "import list - list imported files\n" +
            "import verify - hash saved files\n" +
            "Unicode filenames are supported.\n" +
            "Maximum filename: 240 UTF-8 bytes\n" +
            "Verification reports current SHA-256 values.\n" +
            "import help - show this help\n" +
            "Destination: HOME/imports\n" +
            "Maximum selection: 32 files\n" +
            "Maximum file size: 1073741824 bytes\n" +
            "Existing files are never overwritten.\n" +
            "Import does not install or execute files.\n" +
            "Close persistent Core before importing.\n" +
            "Example: core ls imports\n" +
            "Example: core epkg install imports/app.epkg";
    }

    static ArrayList<Uri> selection(Intent data)
        throws IOException {

        LinkedHashSet<Uri> items =
            new LinkedHashSet<>();

        ClipData clip = data.getClipData();

        if (clip != null) {

            if (clip.getItemCount() > SELECTION_LIMIT)
                throw new IOException(
                    "Selection exceeds file limit");

            for (int i = 0;
                 i < clip.getItemCount(); i++) {

                Uri uri = clip.getItemAt(i).getUri();

                if (uri == null)
                    throw new IOException(
                        "Missing selected document URI");

                items.add(uri);
            }
        }

        if (data.getData() != null)
            items.add(data.getData());

        if (items.isEmpty() ||
            items.size() > SELECTION_LIMIT)
            throw new IOException(
                "Invalid document selection count");

        for (Uri uri : items) {

            if (!"content".equals(uri.getScheme()))
                throw new IOException(
                    "Unsupported document URI scheme");
        }

        return new ArrayList<>(items);
    }

    private static File directory(File path)
        throws Exception {

        try {

            if (!OsConstants.S_ISDIR(
                    Os.lstat(
                        path.getAbsolutePath()).st_mode))
                throw new IOException(
                    "Unsafe import directory");

        } catch (ErrnoException ex) {

            if (ex.errno != OsConstants.ENOENT)
                throw ex;

            if (!path.mkdir() && !path.isDirectory())
                throw new IOException(
                    "Cannot create import directory");

            if (!OsConstants.S_ISDIR(
                    Os.lstat(
                        path.getAbsolutePath()).st_mode))
                throw new IOException(
                    "Unsafe created directory");
        }

        return path;
    }

    private static File home(Context context)
        throws Exception {

        return directory(
            new File(context.getFilesDir(), "home"));
    }

    private static File root(Context context)
        throws Exception {

        return directory(
            new File(home(context), "imports"));
    }

    private static File staging(Context context)
        throws Exception {

        return directory(
            new File(home(context), ".saf-stage"));
    }

    static boolean validName(String name) {

        if (name == null ||
            name.isEmpty() ||
            name.length() > 240)
            return false;

        if (name.startsWith(".") ||
            name.endsWith(".") ||
            name.endsWith(" "))
            return false;

        boolean visible = false;

        for (int i = 0; i < name.length();) {

            int cp = name.codePointAt(i);

            int type = Character.getType(cp);

            if (cp == '/' ||
                cp == '\\' ||
                Character.isISOControl(cp) ||
                type == Character.SURROGATE ||
                type == Character.FORMAT ||
                type == Character.LINE_SEPARATOR ||
                type == Character.PARAGRAPH_SEPARATOR ||
                type == Character.UNASSIGNED)
                return false;

            if (cp == 0xfffe ||
                cp == 0xffff ||
                (cp & 0xffff) == 0xfffe ||
                (cp & 0xffff) == 0xffff)
                return false;

            if (!Character.isWhitespace(cp) &&
                !Character.isSpaceChar(cp))
                visible = true;

            i += Character.charCount(cp);
        }

        if (!visible)
            return false;

        return name.getBytes(
            java.nio.charset.StandardCharsets.UTF_8
        ).length <= 240;
    }

    private static String describeName(String name) {

        if (name == null)
            return "NULL";

        StringBuilder report =
            new StringBuilder();

        int count = 0;

        for (int i = 0;
             i < name.length() && count < 48;) {

            int cp = name.codePointAt(i);

            if (count != 0)
                report.append(' ');

            report.append(String.format(
                Locale.ROOT, "U+%04X", cp));

            i += Character.charCount(cp);
            count++;
        }

        return "UTF16_LENGTH=" + name.length() +
            " CODEPOINTS=" + report;
    }

    private static String hex(byte[] bytes) {

        StringBuilder text =
            new StringBuilder(bytes.length * 2);

        for (byte value : bytes)
            text.append(String.format(
                Locale.ROOT, "%02x", value & 255));

        return text.toString();
    }

    private static String importOne(
        Context context,
        Uri uri,
        File root,
        File staging
    ) throws Exception {

        ContentResolver resolver =
            context.getContentResolver();

        String name = null;
        long declaredSize = -1;

        String[] columns = {
            OpenableColumns.DISPLAY_NAME,
            OpenableColumns.SIZE
        };

        try (Cursor cursor = resolver.query(
                uri, columns, null, null, null)) {

            if (cursor != null && cursor.moveToFirst()) {

                int nameIndex = cursor.getColumnIndex(
                    OpenableColumns.DISPLAY_NAME);

                int sizeIndex = cursor.getColumnIndex(
                    OpenableColumns.SIZE);

                if (nameIndex >= 0 &&
                    !cursor.isNull(nameIndex))
                    name = cursor.getString(nameIndex);

                if (sizeIndex >= 0 &&
                    !cursor.isNull(sizeIndex))
                    declaredSize = cursor.getLong(sizeIndex);
            }
        }

        if (!validName(name))
            throw new IOException(
                "Unsupported or unsafe file name: " +
                describeName(name));

        if (declaredSize > FILE_LIMIT)
            throw new IOException(
                "Document exceeds file size limit");

        File target = new File(root, name);

        try {

            Os.lstat(target.getAbsolutePath());

            throw new IOException(
                "Destination already exists: " + name);

        } catch (ErrnoException ex) {

            if (ex.errno != OsConstants.ENOENT)
                throw ex;
        }

        File temporary = File.createTempFile(
            "import-", ".part", staging);

        try {

            MessageDigest digest =
                MessageDigest.getInstance("SHA-256");

            long total = 0;

            try (
                InputStream input =
                    resolver.openInputStream(uri);

                FileOutputStream output =
                    new FileOutputStream(temporary)
            ) {

                if (input == null)
                    throw new IOException(
                        "Cannot open document stream");

                byte[] buffer =
                    new byte[BUFFER_SIZE];

                int count;

                while ((count = input.read(buffer)) != -1) {

                    if (count == 0)
                        throw new IOException(
                            "Document stream made no progress");

                    if (count > FILE_LIMIT - total)
                        throw new IOException(
                            "Document exceeds file size limit");

                    output.write(buffer, 0, count);

                    digest.update(buffer, 0, count);

                    total += count;
                }

                if (declaredSize >= 0 &&
                    total != declaredSize)
                    throw new IOException(
                        "Document size mismatch");

                output.flush();
                output.getFD().sync();
            }

            String hash = hex(digest.digest());

            // Publish the completed staging file.
            // Do not request replacement of an existing file.
            // Import workers are serialized.

            java.nio.file.Files.move(
                temporary.toPath(),
                target.toPath());

            return "IMPORTED=" + name +
                "\nIMPORT_PATH=imports/" + name +
                "\nIMPORT_BYTES=" + total +
                "\nIMPORT_SHA256=" + hash +
                "\nIMPORT_FILE=PASS";

        } finally {

            if (!temporary.delete() &&
                temporary.exists())
                android.util.Log.w(
                    "EVIX-SAF",
                    "Cannot remove staging file");
        }
    }

    static synchronized String importFiles(
        Context context,
        ArrayList<Uri> items
    ) throws Exception {

        File destination = root(context);
        File temporary = staging(context);

        StringBuilder report =
            new StringBuilder();

        int passed = 0;
        int failed = 0;

        for (int i = 0; i < items.size(); i++) {

            report.append("IMPORT_ITEM=")
                .append(i + 1)
                .append('\n');

            try {

                report.append(
                    importOne(
                        context,
                        items.get(i),
                        destination,
                        temporary));

                report.append('\n');

                passed++;

            } catch (Exception ex) {

                report.append("IMPORT_FILE=FAIL\n")
                    .append("IMPORT_ERROR=")
                    .append(ex.getClass().getSimpleName())
                    .append(": ")
                    .append(safeMessage(ex.getMessage()))
                    .append('\n');

                failed++;
            }
        }

        report.append("IMPORT_SELECTED=")
            .append(items.size())
            .append('\n');

        report.append("IMPORT_SUCCEEDED=")
            .append(passed)
            .append('\n');

        report.append("IMPORT_FAILED=")
            .append(failed)
            .append('\n');

        report.append("SAF_IMPORT=")
            .append(failed == 0 ?
                "PASS" :
                passed == 0 ? "FAIL" : "PARTIAL");

        return report.toString();
    }

    static synchronized String verify(Context context)
        throws Exception {

        File destination = root(context);

        File[] files = destination.listFiles();

        if (files == null)
            throw new IOException(
                "Cannot enumerate imports");

        Arrays.sort(files,
            (first, second) ->
                first.getName().compareTo(
                    second.getName()));

        StringBuilder report =
            new StringBuilder();

        byte[] buffer =
            new byte[BUFFER_SIZE];

        int verified = 0;
        int failed = 0;
        int skipped = 0;
        long totalBytes = 0;

        for (File file : files) {

            String name = file.getName();

            if (!validName(name)) {
                skipped++;
                continue;
            }

            try {

                android.system.StructStat before =
                    Os.lstat(file.getAbsolutePath());

                if (!OsConstants.S_ISREG(
                        before.st_mode)) {

                    skipped++;
                    continue;
                }

                if (verified + failed >= LIST_LIMIT) {
                    skipped++;
                    continue;
                }

                if (before.st_size > FILE_LIMIT)
                    throw new IOException(
                        "File exceeds verification limit");

                MessageDigest digest =
                    MessageDigest.getInstance("SHA-256");

                long total = 0;

                java.io.FileDescriptor descriptor =
                    Os.open(
                        file.getAbsolutePath(),
                        OsConstants.O_RDONLY |
                        OsConstants.O_NOFOLLOW |
                        OsConstants.O_NONBLOCK |
                        OsConstants.O_CLOEXEC,
                        0);

                try (
                    android.os.ParcelFileDescriptor owned =
                        android.os.ParcelFileDescriptor.dup(
                            descriptor);

                    FileInputStream input =
                        new android.os.ParcelFileDescriptor
                            .AutoCloseInputStream(owned)
                ) {

                    android.system.StructStat opened =
                        Os.fstat(descriptor);

                    if (!OsConstants.S_ISREG(
                            opened.st_mode) ||
                        opened.st_ino != before.st_ino ||
                        opened.st_dev != before.st_dev)
                        throw new IOException(
                            "File identity changed");

                    int count;

                    while ((count =
                            input.read(buffer)) != -1) {

                        if (count == 0 ||
                            count > FILE_LIMIT - total)
                            throw new IOException(
                                "Invalid verification stream");

                        digest.update(buffer, 0, count);

                        total += count;
                    }

                    android.system.StructStat after =
                        Os.fstat(descriptor);

                    if (total != opened.st_size ||
                        after.st_size != opened.st_size ||
                        after.st_mtime != opened.st_mtime ||
                        after.st_ctime != opened.st_ctime)
                        throw new IOException(
                            "File changed during verification");

                    android.system.StructStat published =
                        Os.lstat(file.getAbsolutePath());

                    if (published.st_ino != opened.st_ino ||
                        published.st_dev != opened.st_dev ||
                        published.st_size != total ||
                        published.st_mtime != after.st_mtime ||
                        published.st_ctime != after.st_ctime)
                        throw new IOException(
                            "Published file changed");

                } finally {

                    if (descriptor.valid())
                        Os.close(descriptor);
                }

                report.append("VERIFIED_FILE=")
                    .append(name)
                    .append('\n');

                report.append("VERIFIED_BYTES=")
                    .append(total)
                    .append('\n');

                report.append("VERIFIED_SHA256=")
                    .append(hex(digest.digest()))
                    .append('\n');

                verified++;
                totalBytes += total;

            } catch (Exception ex) {

                report.append("VERIFY_FAILED_FILE=")
                    .append(name)
                    .append('\n');

                report.append("VERIFY_ERROR=")
                    .append(ex.getClass().getSimpleName())
                    .append(": ")
                    .append(safeMessage(ex.getMessage()))
                    .append('\n');

                failed++;
            }
        }

        report.append("IMPORT_VERIFIED_FILES=")
            .append(verified)
            .append('\n');

        report.append("IMPORT_VERIFIED_BYTES=")
            .append(totalBytes)
            .append('\n');

        report.append("IMPORT_VERIFY_FAILED=")
            .append(failed)
            .append('\n');

        report.append("IMPORT_VERIFY_SKIPPED=")
            .append(skipped)
            .append('\n');

        report.append("IMPORT_VERIFY=")
            .append(failed != 0 ? "FAIL" :
                skipped != 0 ? "PARTIAL" : "PASS");

        return report.toString();
    }

    private static String safeMessage(String value) {

        if (value == null)
            return "Unknown error";

        StringBuilder result = new StringBuilder();

        for (int i = 0;
             i < value.length() && i < 240; i++) {

            char c = value.charAt(i);

            result.append(
                Character.isISOControl(c) ? '?' : c);
        }

        return result.toString();
    }

    static synchronized String list(Context context)
        throws Exception {

        File destination = root(context);

        File[] files = destination.listFiles();

        if (files == null)
            throw new IOException(
                "Cannot enumerate imports");

        Arrays.sort(files,
            (first, second) ->
                first.getName().compareTo(
                    second.getName()));

        StringBuilder result =
            new StringBuilder("IMPORT_DIRECTORY=");

        result.append(destination.getAbsolutePath())
            .append('\n');

        int total = 0;
        int shown = 0;

        for (File file : files) {

            if (!validName(file.getName()))
                continue;

            if (!OsConstants.S_ISREG(
                    Os.lstat(
                        file.getAbsolutePath()).st_mode))
                continue;

            total++;

            if (shown >= LIST_LIMIT)
                continue;

            result.append("FILE=")
                .append(file.getName())
                .append(" BYTES=")
                .append(file.length())
                .append('\n');

            shown++;
        }

        result.append("IMPORT_FILES=")
            .append(total)
            .append('\n');

        result.append("IMPORT_LIST_SHOWN=")
            .append(shown)
            .append('\n');

        result.append("IMPORT_LIST=PASS");

        return result.toString();
    }
}
