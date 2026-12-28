import java.io.*;
import java.nio.file.*;
import java.util.*;
import org.apache.pdfbox.*;
import org.apache.pdfbox.pdmodel.*;
import org.apache.pdfbox.pdmodel.interactive.digitalsignature.*;
import org.bouncycastle.cert.*;
import org.bouncycastle.cms.*;
import org.bouncycastle.cms.jcajce.*;
import org.bouncycastle.jce.provider.*;

/**
 * Checks the signatures of PDF files with Apache PDFBox and Bouncy Castle, which is inside its app jar. A line for each
 * file: for each signature, in the order they were made, "valid" or "wrong", and "whole" where it is for all of the file
 * or "part" where something was added after it. SignatureReader.cs runs it from its source.
 * Arguments: pairs of a file and its password, which can be empty.
 */
public class CheckSignatures {
    public static void main(String[] args) throws Exception {
        java.util.logging.LogManager.getLogManager().reset();
        java.security.Security.addProvider(new BouncyCastleProvider());
        for (int i = 0; i < args.length; i += 2) System.out.println(read(new File(args[i]), args[i + 1]));
    }

    private static String read(File file, String password) throws Exception {
        byte[] bytes = Files.readAllBytes(file.toPath());
        List<String> all = new ArrayList<>();
        try (PDDocument document = Loader.loadPDF(file, password)) {
            List<PDSignature> signatures = new ArrayList<>(document.getSignatureDictionaries());
            signatures.sort(Comparator.comparingInt(signature -> signature.getByteRange()[2]));
            for (PDSignature signature : signatures) {
                int[] range = signature.getByteRange();
                CMSSignedData message = new CMSSignedData(new CMSProcessableByteArray(signature.getSignedContent(bytes)), signature.getContents(bytes));
                boolean valid = message.getSignerInfos().size() == 1;
                for (SignerInformation signer : message.getSignerInfos().getSigners()) {
                    X509CertificateHolder certificate = (X509CertificateHolder) message.getCertificates().getMatches(signer.getSID()).iterator().next();
                    try { valid &= signer.verify(new JcaSimpleSignerInfoVerifierBuilder().setProvider("BC").build(certificate)); }
                    catch (CMSException wrong) { valid = false; }
                }
                all.add((valid ? "valid" : "wrong") + (range[0] == 0 && range[2] + range[3] == bytes.length ? " whole" : " part"));
            }
        }
        return String.join(", ", all);
    }
}
