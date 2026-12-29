import com.google.zxing.BinaryBitmap;
import com.google.zxing.DecodeHintType;
import com.google.zxing.LuminanceSource;
import com.google.zxing.MultiFormatReader;
import com.google.zxing.RGBLuminanceSource;
import com.google.zxing.ReaderException;
import com.google.zxing.Result;
import com.google.zxing.ResultMetadataType;
import com.google.zxing.common.GlobalHistogramBinarizer;
import com.google.zxing.common.HybridBinarizer;
import java.awt.Color;
import java.awt.Graphics2D;
import java.awt.RenderingHints;
import java.awt.image.BufferedImage;
import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.HexFormat;
import java.util.List;
import java.util.Map;
import javax.imageio.ImageIO;
import org.apache.pdfbox.Loader;
import org.apache.pdfbox.pdmodel.PDDocument;
import org.apache.pdfbox.rendering.ImageType;
import org.apache.pdfbox.rendering.PDFRenderer;

/**
 * Reads QR codes, Data Matrix codes and barcodes for the tests: Apache PDFBox paints the pages, and ZXing reads what is on them. Neither shares code
 * with NuxPdf. Run from its source by tests/NuxPdf.Tests/CodeReader.cs, for many codes at once, as starting Java takes the longest.
 *
 * The first argument is a file with a line for each code: the file it is in, a PDF or a picture; the page, from 1; the
 * password; the dots to the inch; whether edges are smoothed (1 or 0); the left edge, the top edge, the width and the height, in points,
 * of the part of the page that is looked at, or a width of 0 for all of it; a file to write that part to as a picture, or nothing;
 * and whether the separators in a GS1-128 are given (1 or 0).
 * They are divided by tabs. The second argument is the file to write to: for each line the kind of code, its symbology
 * identifier (ISO/IEC 15424: "]Q2" is a QR code that says how its text is written), its text, and how many errors the reader had to
 * correct in it, or an empty line where nothing was read.
 */
public class ReadCodes {
    public static void main(String[] args) throws Exception {
        List<String> found = new ArrayList<>();
        String open = "", painted = "";
        PDDocument document = null;
        BufferedImage page = null;
        for (String line : Files.readAllLines(Path.of(args[0]), StandardCharsets.UTF_8)) {
            String[] part = line.split("\t", -1);
            boolean pdf = part[0].endsWith(".pdf");
            if (!pdf) {
                page = onWhite(ImageIO.read(new File(part[0])));
                painted = "";
            } else {
                if (!open.equals(part[0])) {
                    if (document != null) document.close();
                    document = Loader.loadPDF(new File(part[0]), part[2]);
                    open = part[0];
                    painted = "";
                }
                String wanted = part[1] + " " + part[3] + " " + part[4];
                if (!painted.equals(wanted)) {
                    PDFRenderer renderer = new PDFRenderer(document);
                    if (part[4].equals("0")) {
                        RenderingHints hints = new RenderingHints(RenderingHints.KEY_ANTIALIASING, RenderingHints.VALUE_ANTIALIAS_OFF);
                        hints.put(RenderingHints.KEY_INTERPOLATION, RenderingHints.VALUE_INTERPOLATION_NEAREST_NEIGHBOR);
                        renderer.setRenderingHints(hints);
                    }
                    page = renderer.renderImageWithDPI(Integer.parseInt(part[1]) - 1, Float.parseFloat(part[3]), ImageType.RGB);
                    painted = wanted;
                }
            }
            BufferedImage seen = page;
            double scale = Double.parseDouble(part[3]) / 72, width = Double.parseDouble(part[7]);
            if (width > 0) {
                int left = (int) Math.max(0, Double.parseDouble(part[5]) * scale), top = (int) Math.max(0, Double.parseDouble(part[6]) * scale);
                seen = page.getSubimage(left, top, (int) Math.min(page.getWidth() - left, Math.ceil(width * scale)),
                    (int) Math.min(page.getHeight() - top, Math.ceil(Double.parseDouble(part[8]) * scale)));
            }
            if (!part[9].isEmpty()) ImageIO.write(seen, "png", new File(part[9]));
            Result code = read(seen, part[10].equals("1"));
            found.add(code == null ? "" : code.getBarcodeFormat() + "\t" + code.getResultMetadata().get(ResultMetadataType.SYMBOLOGY_IDENTIFIER)
                + "\t" + HexFormat.of().formatHex(code.getText().getBytes(StandardCharsets.UTF_8))
                + "\t" + code.getResultMetadata().getOrDefault(ResultMetadataType.ERRORS_CORRECTED, ""));
        }
        if (document != null) document.close();
        Files.write(Path.of(args[1]), found, StandardCharsets.UTF_8);
    }

    private static BufferedImage onWhite(BufferedImage image) {
        BufferedImage white = new BufferedImage(image.getWidth(), image.getHeight(), BufferedImage.TYPE_INT_RGB);
        Graphics2D g = white.createGraphics();
        g.drawImage(image, 0, 0, Color.WHITE, null);
        g.dispose();
        return white;
    }

    /**
     * Of a picture that stands still, ZXing misses about one code in two hundred, of those that it makes itself too: something in them looks
     * like one of their corners. A camera moves, and so a picture that was not read is turned a little and tried again.
     */
    private static Result read(BufferedImage image, boolean gs1) {
        for (int degrees : new int[] {0, 7, 20, 45}) {
            Result code = readOnce(degrees == 0 ? image : turned(image, degrees), gs1);
            if (code != null) return code;
        }
        return null;
    }

    private static BufferedImage turned(BufferedImage image, int degrees) {
        int side = (int) Math.ceil(Math.hypot(image.getWidth(), image.getHeight()));
        BufferedImage turned = new BufferedImage(side, side, BufferedImage.TYPE_INT_RGB);
        Graphics2D g = turned.createGraphics();
        g.setColor(Color.WHITE);
        g.fillRect(0, 0, side, side);
        g.setRenderingHint(RenderingHints.KEY_INTERPOLATION, RenderingHints.VALUE_INTERPOLATION_BILINEAR);
        g.rotate(Math.toRadians(degrees), side / 2.0, side / 2.0);
        g.drawImage(image, (side - image.getWidth()) / 2, (side - image.getHeight()) / 2, null);
        g.dispose();
        return turned;
    }

    /** ZXing has two ways to tell dark from light. */
    private static Result readOnce(BufferedImage image, boolean gs1) {
        int width = image.getWidth(), height = image.getHeight();
        LuminanceSource source = new RGBLuminanceSource(width, height, image.getRGB(0, 0, width, height, null, 0, width));
        Map<DecodeHintType, Object> hints = gs1 ? Map.of(DecodeHintType.TRY_HARDER, Boolean.TRUE, DecodeHintType.ASSUME_GS1, Boolean.TRUE)
            : Map.of(DecodeHintType.TRY_HARDER, Boolean.TRUE);
        for (var binarizer : List.of(new HybridBinarizer(source), new GlobalHistogramBinarizer(source))) {
            try {
                return new MultiFormatReader().decode(new BinaryBitmap(binarizer), hints);
            } catch (ReaderException nothing) {
                // The next one, or none.
            }
        }
        return null;
    }
}
