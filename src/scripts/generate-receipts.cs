#!/usr/bin/env dotnet
#:package SkiaSharp
#:package SkiaSharp.NativeAssets.Linux.NoDependencies
#:package System.CommandLine
#:project ../shared/ContosoTravel.Shared/ContosoTravel.Shared.csproj
#:include _common/ConsoleOutput.cs

// Regenerates the synthetic receipt images REC-001.png to REC-004.png in data/fixtures/receipts. The JSON next to each
// image is the source of truth; keep the text below in step with it. A port of generate_receipts.py that draws the
// same receipts the same way: Python's Mersenne Twister seeds the paper noise, rules, and barcodes, and the blur and
// the slight rotation follow Pillow's GaussianBlur and BICUBIC rotate. Text is set in the DejaVu Sans Mono fonts in
// assets/fonts (release 2.37, the fonts the Python script used on Linux; see assets/fonts/LICENSE). The glyph outlines
// come from the font files and SkiaSharp fills them, so the images do not depend on the fonts or the font engine of
// the OS: every OS writes the same pixels.
//
//   dotnet run --file src/scripts/generate-receipts.cs
//   dotnet run --file src/scripts/generate-receipts.cs -- --output <folder>
using System.CommandLine;
using System.CommandLine.Invocation;
using System.Globalization;
using System.Numerics;
using ContosoTravel.Scripts;
using ContosoTravel.Shared;
using SkiaSharp;

var outputOption = new Option<DirectoryInfo>("--output")
{
    Description = "Folder to write the images to (default: data/fixtures/receipts in this repository).",
    HelpName = "dir",
};
var command = new RootCommand(
    "Rebuilds the synthetic receipt images REC-001.png to REC-004.png from fixture values. Rewrites "
    + "data/fixtures/receipts/REC-*.png unless --output names another folder.")
{
    outputOption,
};
command.SetAction(parseResult =>
{
    var root = RepositoryPaths.FindRoot();
    var output = parseResult.GetValue(outputOption)?.FullName ?? Path.Combine(root, "data", "fixtures", "receipts");
    Directory.CreateDirectory(output);
    var fontFolder = Path.Combine(root, "src", "scripts", "assets", "fonts");
    using var regular = TrueTypeFont.Load(Path.Combine(fontFolder, "DejaVuSansMono.ttf"));
    using var bold = TrueTypeFont.Load(Path.Combine(fontFolder, "DejaVuSansMono-Bold.ttf"));
    var fonts = new Fonts(regular, bold);
    Receipts.Rec001(fonts).Save(Path.Combine(output, "REC-001.png"), angle: 0.4);
    Receipts.Rec002(fonts).Save(Path.Combine(output, "REC-002.png"), angle: -0.6);
    Receipts.Rec003(fonts).Save(Path.Combine(output, "REC-003.png"), angle: 0.3);
    Receipts.Rec004(fonts).Save(Path.Combine(output, "REC-004.png"), angle: -0.35);
    var written = Directory.EnumerateFiles(output, "REC-*.png").Select(Path.GetFileName).Order(StringComparer.Ordinal);
    Console.WriteLine($"Wrote: [{string.Join(", ", written.Select(name => $"'{name}'"))}]");
    return 0;
});

return await ConsoleOutput.RunAsync(async cancellationToken =>
{
    var parseResult = command.Parse(args);
    if (parseResult.Action is ParseErrorAction)
    {
        // Bad arguments print their errors and the help to stderr and exit with 2.
        await parseResult.InvokeAsync(new InvocationConfiguration { Output = Console.Error }, cancellationToken);
        return 2;
    }

    // ConsoleOutput.RunAsync handles failures and Ctrl+C, so System.CommandLine does neither.
    return await parseResult.InvokeAsync(
        new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null },
        cancellationToken);
});

/// <summary>The four receipts, line for line as generate_receipts.py draws them.</summary>
internal static class Receipts
{
    public static Receipt Rec001(Fonts fonts)
    {
        var receipt = new Receipt(640, 1040, warm: true, seed: 1);
        var (fH, fM, fR, fXs) = (fonts.Bold(30), fonts.Bold(20), fonts.Regular(19), fonts.Regular(15));
        var y = 40;
        receipt.Center("SEA-TAC INT'L AIRPORT", y, fH); y += 38;
        receipt.Center("TERMINAL PARKING GARAGE", y, fM); y += 30;
        receipt.Center("17801 International Blvd, Seattle WA", y, fXs); y += 22;
        receipt.Center("Tel  (206) 555-0139   Lot: TG-4", y, fXs); y += 30;
        receipt.Rule(y); y += 18;
        foreach (var row in (string[])[
            "RECEIPT #  0025-778142",
            "TERMINAL:  4 - Blue B",
            "ENTRY   :  OCT 11 2027  06:12",
            "EXIT    :  OCT 15 2027  22:47",
            "DURATION:  4 days 16h 35m",
        ])
        {
            receipt.Text(30, y, row, fR); y += 26;
        }

        y += 4; receipt.Rule(y); y += 18;
        foreach (var row in (string[])[
            "RATE   ECONOMY DAILY          $ 26.00",
            "DAYS                             x 5",
            "SUBTOTAL                     $130.00",
            "WA STATE TAX  10.25%          $13.33",
            "AIRPORT FEE                    $2.50",
        ])
        {
            receipt.Text(30, y, row, fR); y += 26;
        }

        y += 4; receipt.Rule(y, dashed: false); y += 14;
        receipt.Text(30, y, "TOTAL USD                    $145.83", fM, shade: 20); y += 34;
        receipt.Rule(y, dashed: false); y += 20;
        foreach (var row in (string[])["PAID   VISA ***4128", "AUTH   840712", "MERCHANT ID  SEA-PKG-4"])
        {
            receipt.Text(30, y, row, fR); y += 26;
        }

        y += 14;
        receipt.Center("THANK YOU  DRIVE SAFELY", y, fM); y += 34;
        receipt.Center("Keep receipt for reimbursement", y, fXs); y += 50;
        receipt.Barcode(y, seed: 11); y += 70;
        receipt.Center("0025 7781 42  SEA-TG-4", y, fXs);
        return receipt;
    }

    public static Receipt Rec002(Fonts fonts)
    {
        var receipt = new Receipt(640, 1080, warm: true, seed: 2);
        var (fH, fM, fR, fXs) = (fonts.Bold(28), fonts.Bold(20), fonts.Regular(19), fonts.Regular(15));
        var y = 40;
        receipt.Center("AEROPORT PARIS - CDG", y, fH); y += 34;
        receipt.Center("PARKING PC - TERMINAL 2E", y, fM); y += 28;
        receipt.Center("95700 Roissy-en-France", y, fXs); y += 20;
        receipt.Center("Tel 01 70 36 39 50   Lot: PC-B12", y, fXs); y += 26;
        receipt.Rule(y); y += 16;
        foreach (var row in (string[])[
            "RECU N   4471-902",
            "TICKET       B12-88245",
            "ENTREE      08 NOV 2027  17:24",
            "SORTIE      10 NOV 2027  09:52",
            "DUREE       1 j 16h 28m",
        ])
        {
            receipt.Text(30, y, row, fR); y += 26;
        }

        y += 4; receipt.Rule(y); y += 16;
        foreach (var row in (string[])[
            "FORFAIT 3 JOURS             96,00 EUR",
            "JOURS FACTURES                    x 3",
            "SOUS-TOTAL HT              96,00 EUR",
            "TVA 20%                    19,20 EUR",
            "FRAIS AEROPORT              1,80 EUR",
        ])
        {
            receipt.Text(30, y, row, fR); y += 26;
        }

        y += 4; receipt.Rule(y, dashed: false); y += 14;
        receipt.Text(30, y, "MONTANT TTC               117,00 EUR", fM, shade: 20); y += 34;
        receipt.Rule(y, dashed: false); y += 18;
        foreach (var row in (string[])["PAIEMENT   CB ***7712", "AUTORISATION  201884", "TVA N   FR 22 449 671 002"])
        {
            receipt.Text(30, y, row, fR); y += 26;
        }

        y += 14;
        receipt.Center("MERCI DE VOTRE VISITE", y, fM); y += 30;
        receipt.Center("Conservez ce ticket pour remboursement", y, fXs); y += 40;
        receipt.Barcode(y, seed: 22); y += 70;
        receipt.Center("4471 9020  CDG PC-B12", y, fXs);
        return receipt;
    }

    public static Receipt Rec003(Fonts fonts)
    {
        var receipt = new Receipt(780, 1080, warm: false, seed: 3);
        var (fH, fM, fR, fXs) = (fonts.Bold(30), fonts.Bold(20), fonts.Regular(18), fonts.Regular(15));
        var y = 44;
        receipt.Center("HOTEL LOUVRE RIVOLI", y, fH); y += 34;
        receipt.Center("12 rue de Rivoli, 75001 Paris", y, fXs); y += 20;
        receipt.Center("GUEST FOLIO", y, fM); y += 30;
        receipt.Rule(y); y += 20;
        foreach (var row in (string[])[
            "Guest         Krystal McKinney",
            "Company       Contoso",
            "Room          412 (Superior King)",
            "Arrival       18 Oct 2027",
            "Departure     21 Oct 2027",
            "Folio #       LR-2027-04412",
        ])
        {
            receipt.Text(40, y, row, fR); y += 24;
        }

        y += 6; receipt.Rule(y); y += 16;
        receipt.Text(40, y, "Date       Description                      Amount", fR); y += 22;
        receipt.Rule(y); y += 12;
        foreach (var (date, description, amount) in ((string, string, string)[])[
            ("18 Oct", "Room  Superior King", "285.00 EUR"),
            ("18 Oct", "City Tax / Taxe de sejour", "  4.40 EUR"),
            ("19 Oct", "Room  Superior King", "285.00 EUR"),
            ("19 Oct", "City Tax / Taxe de sejour", "  4.40 EUR"),
            ("19 Oct", "Room service - Continental", " 32.00 EUR"),
            ("20 Oct", "Room  Superior King", "285.00 EUR"),
            ("20 Oct", "City Tax / Taxe de sejour", "  4.40 EUR"),
            ("20 Oct", "Minibar (2x wine, 1x snacks)", " 46.00 EUR"),
            ("20 Oct", "In-room movie", " 14.00 EUR"),
            ("21 Oct", "VAT 20% on room and services", "192.16 EUR"),
        ])
        {
            receipt.Text(40, y, date, fR);
            receipt.Text(150, y, description, fR);
            receipt.Text(610, y, amount, fR);
            y += 22;
        }

        y += 6; receipt.Rule(y); y += 14;
        receipt.Text(40, y, "SUBTOTAL", fM, shade: 20);
        receipt.Text(610, y, "1152.36 EUR", fM, shade: 20); y += 26;
        receipt.Text(40, y, "TOTAL DUE", fM, shade: 20);
        receipt.Text(610, y, "1152.36 EUR", fM, shade: 20); y += 32;
        receipt.Rule(y, dashed: false); y += 18;
        foreach (var row in (string[])["Payment       VISA ****4128        Auth 771402", "Status        SETTLED"])
        {
            receipt.Text(40, y, row, fR); y += 24;
        }

        y += 18;
        receipt.Center("Thank you for staying with us", y, fM); y += 30;
        receipt.Center("SIRET 449 671 002 00021   TVA FR22449671002", y, fXs);
        return receipt;
    }

    public static Receipt Rec004(Fonts fonts)
    {
        var receipt = new Receipt(780, 1040, warm: false, seed: 4);
        var (fH, fM, fR, fXs) = (fonts.Bold(30), fonts.Bold(20), fonts.Regular(18), fonts.Regular(15));
        var y = 44;
        receipt.Center("PREFERRED-AM CAR RENTAL", y, fH); y += 34;
        receipt.Center("Boston Logan Intl. - Terminal C", y, fXs); y += 20;
        receipt.Center("RENTAL AGREEMENT / RECEIPT", y, fM); y += 30;
        receipt.Rule(y); y += 20;
        foreach (var row in (string[])[
            "Renter         Krystal McKinney",
            "Agreement #    PA-BOS-2027-01184",
            "Vehicle        Midsize Sedan (2027)",
            "Class          Midsize",
            "Pickup         06 Dec 2027 09:20",
            "Return         09 Dec 2027 09:20",
            "Days billed    3",
        ])
        {
            receipt.Text(40, y, row, fR); y += 24;
        }

        y += 6; receipt.Rule(y); y += 16;
        receipt.Text(40, y, "Item                                       Amount", fR); y += 20;
        receipt.Rule(y); y += 12;
        foreach (var (description, amount) in ((string, string)[])[
            ("Base rate       3 x $62.00", "$186.00"),
            ("Prepaid fuel option", " $58.00"),
            ("Optional insurance (LDW)", " $87.00"),
            ("Vehicle license fee", "  $9.00"),
            ("Airport concession recovery", " $22.35"),
            ("MA sales tax 6.25%", " $22.72"),
        ])
        {
            receipt.Text(40, y, description, fR);
            receipt.Text(640, y, amount, fR);
            y += 22;
        }

        y += 6; receipt.Rule(y); y += 14;
        receipt.Text(40, y, "TOTAL USD", fM, shade: 20);
        receipt.Text(640, y, "$385.07", fM, shade: 20); y += 32;
        receipt.Rule(y, dashed: false); y += 18;
        foreach (var row in (string[])[
            "Payment      VISA ****4128     Auth 991284",
            "Fuel policy  Prepaid  (not consumed for reimb.)",
            "Insurance    LDW purchased at counter",
        ])
        {
            receipt.Text(40, y, row, fR); y += 24;
        }

        y += 18;
        receipt.Center("Thank you for driving Preferred-Am", y, fM); y += 30;
        receipt.Center("Fed EIN  22-7018842   MA VRT  118-441", y, fXs);
        return receipt;
    }
}

/// <summary>The regular and bold fonts, sized on request.</summary>
internal sealed record Fonts(TrueTypeFont RegularFont, TrueTypeFont BoldFont)
{
    public Face Regular(int size) => new(RegularFont, size);

    public Face Bold(int size) => new(BoldFont, size);
}

/// <summary>
/// One receipt as an RGB image, drawn the way generate_receipts.py draws on a Pillow image: the paper, then rules,
/// text, and barcodes, then <see cref="Save"/> blurs, rotates, and writes it.
/// </summary>
internal sealed class Receipt
{
    private readonly int width;
    private readonly int height;
    private readonly byte[] pixels;

    /// <summary>_paper(): warm or cool paper with 2% speckle and six faint vertical streaks.</summary>
    public Receipt(int width, int height, bool warm, int seed)
    {
        this.width = width;
        this.height = height;
        pixels = new byte[width * height * 3];
        byte[] paper = warm ? [252, 249, 240] : [250, 250, 248];
        for (var i = 0; i < pixels.Length; i++)
        {
            pixels[i] = paper[i % 3];
        }

        var random = new PythonRandom((uint)seed);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (random.Random() < 0.02)
                {
                    var jitter = random.RandInt(-8, 4);
                    for (var channel = 0; channel < 3; channel++)
                    {
                        pixels[((y * width) + x) * 3 + channel] = (byte)Math.Clamp(paper[channel] + jitter, 0, 255);
                    }
                }
            }
        }

        for (var i = 0; i < 6; i++)
        {
            var x = random.RandInt(0, width - 1);
            var shade = random.RandInt(230, 245);
            Fill(x, 0, x, height - 1, (byte)shade, (byte)shade, (byte)(shade - 5));
        }
    }

    /// <summary>_center(): <paramref name="text"/> centered the way Pillow centered its text bounding box.</summary>
    public void Center(string text, int y, Face face, byte shade = 30) => Text((width - face.Width(text)) / 2.0, y, text, face, shade);

    /// <summary>
    /// ImageDraw.text() with its default anchor: <paramref name="y"/> is the top of the ascender, and the pen starts at
    /// <paramref name="x"/> and moves in 1/64 pixel steps, with each glyph placed on a whole pixel as Pillow placed it.
    /// </summary>
    public void Text(double x, int y, string text, Face face, byte shade = 30)
    {
        var left = (int)x;
        var pen = (int)Math.Round((x - left) * 64, MidpointRounding.AwayFromZero);
        var baseline = y + face.Ascender;
        using var outline = new SKPathBuilder();
        foreach (var glyph in face.Font.Glyphs(text))
        {
            face.Font.AddOutline(outline, glyph, left + Face.Pixel(pen), baseline, face.Size);
            pen += face.Advance(glyph);
        }

        using var path = outline.Detach();
        Fill(path, shade);
    }

    /// <summary>_line(): a dashed or solid rule from x = 20 to the right margin.</summary>
    public void Rule(int y, bool dashed = true)
    {
        if (!dashed)
        {
            Fill(20, y, width - 20, y, 60, 60, 60);
            return;
        }

        for (var x = 20; x < width - 20; x += 12)
        {
            Fill(x, y, x + 6, y, 60, 60, 60);
        }
    }

    /// <summary>_barcode(): random bars 1 to 5 pixels wide with 1 to 4 pixel gaps, 61 pixels tall.</summary>
    public void Barcode(int y, int seed)
    {
        var random = new PythonRandom((uint)seed);
        var x = 60;
        while (x < width - 60)
        {
            var barWidth = random.RandInt(1, 5);
            Fill(x, y, x + barWidth, y + 60, 30, 30, 30);
            x += barWidth + random.RandInt(1, 4);
        }
    }

    /// <summary>_finish() and save(): blur, rotate by <paramref name="angle"/> degrees counterclockwise onto white, and write a PNG.</summary>
    public void Save(string path, double angle)
    {
        GaussianBlur(0.4f);
        var (rotated, rotatedWidth, rotatedHeight) = Rotate(angle);
        using var bitmap = new SKBitmap(new SKImageInfo(rotatedWidth, rotatedHeight, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var target = bitmap.GetPixelSpan();
        for (var y = 0; y < rotatedHeight; y++)
        {
            for (var x = 0; x < rotatedWidth; x++)
            {
                var from = ((y * rotatedWidth) + x) * 3;
                var to = (y * bitmap.RowBytes) + (x * 4);
                target[to] = rotated[from];
                target[to + 1] = rotated[from + 1];
                target[to + 2] = rotated[from + 2];
                target[to + 3] = 255;
            }
        }

        using var pixmap = bitmap.PeekPixels();
        using var png = pixmap.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.AllFilters, zLibLevel: 9))
            ?? throw new ScriptException($"SkiaSharp could not encode {path} as PNG.");
        File.WriteAllBytes(path, png.AsSpan());
    }

    // ImageDraw.line() and rectangle(): every pixel from (x0, y0) to (x1, y1) inclusive, clipped to the image.
    private void Fill(int x0, int y0, int x1, int y1, byte red, byte green, byte blue)
    {
        for (var y = Math.Max(y0, 0); y <= Math.Min(y1, height - 1); y++)
        {
            for (var x = Math.Max(x0, 0); x <= Math.Min(x1, width - 1); x++)
            {
                var offset = ((y * width) + x) * 3;
                pixels[offset] = red;
                pixels[offset + 1] = green;
                pixels[offset + 2] = blue;
            }
        }
    }

    // Fills a path in a shade of gray: SkiaSharp rasterizes the antialiased coverage, and the coverage blends into the
    // image with Pillow's rounding.
    private void Fill(SKPath path, byte shade)
    {
        var bounds = path.Bounds;
        var left = Math.Max(0, (int)Math.Floor(bounds.Left) - 1);
        var top = Math.Max(0, (int)Math.Floor(bounds.Top) - 1);
        var right = Math.Min(width, (int)Math.Ceiling(bounds.Right) + 1);
        var bottom = Math.Min(height, (int)Math.Ceiling(bounds.Bottom) + 1);
        if (path.IsEmpty || right <= left || bottom <= top)
        {
            return;
        }

        using var mask = new SKBitmap(new SKImageInfo(right - left, bottom - top, SKColorType.Alpha8, SKAlphaType.Premul));
        mask.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(mask))
        using (var paint = new SKPaint { IsAntialias = true, Color = SKColors.Black })
        {
            canvas.Translate(-left, -top);
            canvas.DrawPath(path, paint);
        }

        var coverage = mask.GetPixelSpan();
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                int alpha = coverage[((y - top) * mask.RowBytes) + x - left];
                if (alpha == 0)
                {
                    continue;
                }

                var offset = ((y * width) + x) * 3;
                for (var channel = 0; channel < 3; channel++)
                {
                    // Pillow's BLEND: (background * (255 - alpha) + ink * alpha) / 255 with DIV255 rounding.
                    var blended = (pixels[offset + channel] * (255 - alpha)) + (shade * alpha) + 128;
                    pixels[offset + channel] = (byte)(((blended >> 8) + blended) >> 8);
                }
            }
        }
    }

    // ImageFilter.GaussianBlur(radius): Pillow's three passes of an extended box blur along the rows, then three along
    // the columns. The fractional box radius gives the pixels just outside the box a partial weight.
    private void GaussianBlur(float radius)
    {
        const int passes = 3;
        var sigma2 = radius * radius / passes;
        var length = (float)Math.Sqrt((12.0 * sigma2) + 1.0);
        var whole = (float)Math.Floor((length - 1.0) / 2.0);
        var fraction = ((2 * whole) + 1) * ((whole * (whole + 1)) - (3 * sigma2));
        fraction /= 6 * (sigma2 - ((whole + 1) * (whole + 1)));
        var boxRadius = whole + fraction;
        var inner = (int)boxRadius;
        var innerWeight = (uint)((1 << 24) / ((boxRadius * 2) + 1));
        var outerWeight = ((1u << 24) - ((uint)((inner * 2) + 1) * innerWeight)) / 2;
        for (var pass = 0; pass < passes; pass++)
        {
            BoxBlur(alongRows: true, inner, innerWeight, outerWeight);
        }

        for (var pass = 0; pass < passes; pass++)
        {
            BoxBlur(alongRows: false, inner, innerWeight, outerWeight);
        }
    }

    // One pass of Pillow's ImagingLineBoxBlur over every row or column, repeating the edge pixels.
    private void BoxBlur(bool alongRows, int inner, uint innerWeight, uint outerWeight)
    {
        var lines = alongRows ? height : width;
        var length = alongRows ? width : height;
        var step = alongRows ? 3 : width * 3;
        var lineStep = alongRows ? width * 3 : 3;
        var line = new byte[length * 3];
        for (var index = 0; index < lines; index++)
        {
            var start = index * lineStep;
            for (var i = 0; i < length; i++)
            {
                line[i * 3] = pixels[start + (i * step)];
                line[(i * 3) + 1] = pixels[start + (i * step) + 1];
                line[(i * 3) + 2] = pixels[start + (i * step) + 2];
            }

            for (var i = 0; i < length; i++)
            {
                for (var channel = 0; channel < 3; channel++)
                {
                    uint sum = 0;
                    for (var k = -inner; k <= inner; k++)
                    {
                        sum += line[(Math.Clamp(i + k, 0, length - 1) * 3) + channel];
                    }

                    var outer = (uint)(line[(Math.Clamp(i - inner - 1, 0, length - 1) * 3) + channel] + line[(Math.Clamp(i + inner + 1, 0, length - 1) * 3) + channel]);
                    var total = (sum * innerWeight) + (outer * outerWeight);
                    pixels[start + (i * step) + channel] = (byte)((total + (1u << 23)) >> 24);
                }
            }
        }
    }

    // Image.rotate(angle, resample=BICUBIC, expand=True, fillcolor=white): Pillow's matrix and output size, and its
    // bicubic filter (a = -1), which truncates to bytes. Pixels whose centers map outside the receipt stay white.
    private (byte[] Pixels, int Width, int Height) Rotate(double degrees)
    {
        var angle = -(degrees * (Math.PI / 180.0));
        double a = Round15(Math.Cos(angle)), b = Round15(Math.Sin(angle)), d = Round15(-Math.Sin(angle)), e = Round15(Math.Cos(angle));
        double centerX = width / 2.0, centerY = height / 2.0;
        var c = (a * -centerX) + (b * -centerY) + 0.0 + centerX;
        var f = (d * -centerX) + (e * -centerY) + 0.0 + centerY;
        double[] cornersX = [c, (a * width) + c, (a * width) + (b * height) + c, (b * height) + c];
        double[] cornersY = [f, (d * width) + f, (d * width) + (e * height) + f, (e * height) + f];
        var newWidth = (int)(Math.Ceiling(cornersX.Max()) - Math.Floor(cornersX.Min()));
        var newHeight = (int)(Math.Ceiling(cornersY.Max()) - Math.Floor(cornersY.Min()));
        double shiftX = -(newWidth - width) / 2.0, shiftY = -(newHeight - height) / 2.0;
        (c, f) = ((a * shiftX) + (b * shiftY) + c, (d * shiftX) + (e * shiftY) + f);

        var output = new byte[newWidth * newHeight * 3];
        Array.Fill(output, (byte)255);
        for (var y = 0; y < newHeight; y++)
        {
            for (var x = 0; x < newWidth; x++)
            {
                var sourceX = (a * (x + 0.5)) + (b * (y + 0.5)) + c;
                var sourceY = (d * (x + 0.5)) + (e * (y + 0.5)) + f;
                if (sourceX < 0 || sourceX >= width || sourceY < 0 || sourceY >= height)
                {
                    continue;
                }

                sourceX -= 0.5;
                sourceY -= 0.5;
                var column = Floor(sourceX);
                var row = Floor(sourceY);
                var dx = sourceX - column;
                var dy = sourceY - row;
                column--;
                row--;
                for (var channel = 0; channel < 3; channel++)
                {
                    var v1 = Cubic(Math.Clamp(row, 0, height - 1), column, channel, dx);
                    var v2 = row + 1 >= 0 && row + 1 < height ? Cubic(row + 1, column, channel, dx) : v1;
                    var v3 = row + 2 >= 0 && row + 2 < height ? Cubic(row + 2, column, channel, dx) : v2;
                    var v4 = row + 3 >= 0 && row + 3 < height ? Cubic(row + 3, column, channel, dx) : v3;
                    var value = Cubic(v1, v2, v3, v4, dy);
                    output[((y * newWidth) + x) * 3 + channel] = value <= 0 ? (byte)0 : value >= 255 ? (byte)255 : (byte)value;
                }
            }
        }

        return (output, newWidth, newHeight);
    }

    private double Cubic(int row, int column, int channel, double d)
    {
        var offset = row * width;
        int Sample(int x) => pixels[((offset + Math.Clamp(x, 0, width - 1)) * 3) + channel];
        return Cubic(Sample(column), Sample(column + 1), Sample(column + 2), Sample(column + 3), d);
    }

    private static double Cubic(double v1, double v2, double v3, double v4, double d)
    {
        var p1 = v2;
        var p2 = -v1 + v3;
        var p3 = (2 * (v1 - v2)) + v3 - v4;
        var p4 = -v1 + v2 - v3 + v4;
        return p1 + (d * (p2 + (d * (p3 + (d * p4)))));
    }

    // Pillow's FLOOR macro.
    private static int Floor(double value) => value < 0 ? (int)Math.Floor(value) : (int)value;

    // Python's round(value, 15): the double nearest to the value rounded to 15 decimal places.
    private static double Round15(double value) =>
        double.Parse(value.ToString("F15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}

/// <summary>A font at one pixel size, measured the way Pillow with libraqm measured it.</summary>
internal sealed record Face(TrueTypeFont Font, int Size)
{
    /// <summary>The baseline below the top of the text: FreeType's ascender, rounded to 1/64 pixel and then to a whole pixel.</summary>
    public int Ascender => ((int)Math.Floor((Font.Ascender * Size * 64.0 / Font.UnitsPerEm) + 0.5) + 32) >> 6;

    /// <summary>Pillow's PIXEL(): a 1/64 pixel position rounded to a whole pixel.</summary>
    public static int Pixel(int position) => (position + 32) >> 6;

    /// <summary>The unhinted advance of <paramref name="glyph"/> in 1/64 pixels, as HarfBuzz reported it to Pillow.</summary>
    public int Advance(ushort glyph) => (int)Math.Floor((Font.AdvanceUnits(glyph) * Size * 64.0 / Font.UnitsPerEm) + 0.5);

    /// <summary>The width of Pillow's textbbox: from the pen start or the leftmost ink to the pen end or the rightmost ink.</summary>
    public int Width(string text)
    {
        int position = 0, left = 0, right = 0;
        foreach (var glyph in Font.Glyphs(text))
        {
            var pen = Pixel(position);
            position += Advance(glyph);
            right = Math.Max(right, Pixel(position));
            if (Font.HorizontalExtent(glyph) is var (min, max))
            {
                left = Math.Min(left, pen + (int)Math.Floor(min * Size / Font.UnitsPerEm));
                right = Math.Max(right, pen + (int)Math.Ceiling(max * Size / Font.UnitsPerEm));
            }
        }

        return right - left;
    }
}

/// <summary>
/// The glyph outlines and metrics of a TrueType font, read from its head, hhea, hmtx, loca, and glyf tables. SkiaSharp
/// loads the file and maps characters to glyphs, but the outlines come from the font data rather than the font engine
/// of the OS (DirectWrite, Core Text, or FreeType), so every OS gets exactly the same shapes.
/// </summary>
internal sealed class TrueTypeFont : IDisposable
{
    private readonly SKTypeface typeface;
    private readonly byte[] glyf;
    private readonly byte[] loca;
    private readonly byte[] hmtx;
    private readonly bool longOffsets;
    private readonly int horizontalMetrics;
    private readonly Dictionary<ushort, Point[][]> outlines = [];

    private TrueTypeFont(SKTypeface typeface)
    {
        this.typeface = typeface;
        var head = Table("head");
        var hhea = Table("hhea");
        UnitsPerEm = UInt16(head, 18);
        longOffsets = Int16(head, 50) != 0;
        Ascender = Int16(hhea, 4);
        horizontalMetrics = UInt16(hhea, 34);
        hmtx = Table("hmtx");
        loca = Table("loca");
        glyf = Table("glyf");
    }

    /// <summary>Font units per em.</summary>
    public int UnitsPerEm { get; }

    /// <summary>The hhea ascender in font units.</summary>
    public int Ascender { get; }

    /// <exception cref="ScriptException">The file is missing or is not a TrueType font.</exception>
    public static TrueTypeFont Load(string path)
    {
        var typeface = File.Exists(path) ? SKTypeface.FromFile(path) : null;
        return typeface is null
            ? throw new ScriptException($"Cannot load the font {path}. Restore src/scripts/assets/fonts from the repository.")
            : new TrueTypeFont(typeface);
    }

    /// <summary>The glyphs for the characters of <paramref name="text"/>, from the font's cmap.</summary>
    public ushort[] Glyphs(string text) => typeface.GetGlyphs(text);

    /// <summary>The advance width of <paramref name="glyph"/> in font units.</summary>
    public int AdvanceUnits(ushort glyph) => UInt16(hmtx, 4 * Math.Min((int)glyph, horizontalMetrics - 1));

    /// <summary>The smallest and largest x of the glyph's points in font units, or null for an empty glyph such as the space.</summary>
    public (double Min, double Max)? HorizontalExtent(ushort glyph)
    {
        var points = Outline(glyph).SelectMany(contour => contour).ToList();
        return points.Count == 0 ? null : (points.Min(point => point.X), points.Max(point => point.X));
    }

    /// <summary>Adds the outline of <paramref name="glyph"/> at <paramref name="size"/> pixels per em, with its origin at (<paramref name="x"/>, <paramref name="baseline"/>).</summary>
    public void AddOutline(SKPathBuilder path, ushort glyph, int x, int baseline, int size)
    {
        // Font units become pixels, and y turns from up to down. Every coordinate is a multiple of 1/4096 pixel, which
        // a float holds exactly, so SkiaSharp gets the same path on every OS.
        SKPoint Scale(Point point) => new((float)(x + (point.X * size / UnitsPerEm)), (float)(baseline - (point.Y * size / UnitsPerEm)));
        foreach (var contour in Outline(glyph))
        {
            // A TrueType contour is a quadratic B-spline: two off-curve points in a row imply an on-curve point midway.
            var first = Array.FindIndex(contour, point => point.OnCurve);
            var start = first >= 0 ? contour[first] : Midpoint(contour[^1], contour[0]);
            var begin = first >= 0 ? first + 1 : 0;
            var count = first >= 0 ? contour.Length - 1 : contour.Length;
            path.MoveTo(Scale(start));
            Point? control = null;
            for (var i = 0; i < count; i++)
            {
                var point = contour[(begin + i) % contour.Length];
                if (point.OnCurve)
                {
                    if (control is { } pending)
                    {
                        path.QuadTo(Scale(pending), Scale(point));
                    }
                    else
                    {
                        path.LineTo(Scale(point));
                    }

                    control = null;
                }
                else
                {
                    if (control is { } pending)
                    {
                        path.QuadTo(Scale(pending), Scale(Midpoint(pending, point)));
                    }

                    control = point;
                }
            }

            if (control is { } last)
            {
                path.QuadTo(Scale(last), Scale(start));
            }

            path.Close();
        }
    }

    public void Dispose() => typeface.Dispose();

    private static Point Midpoint(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2, OnCurve: true);

    private static int UInt16(byte[] data, int offset) => (data[offset] << 8) | data[offset + 1];

    private static int Int16(byte[] data, int offset) => (short)UInt16(data, offset);

    private static double F2Dot14(byte[] data, int offset) => Int16(data, offset) / 16384.0;

    private byte[] Table(string tag)
    {
        var id = (uint)((tag[0] << 24) | (tag[1] << 16) | (tag[2] << 8) | tag[3]);
        return typeface.TryGetTableData(id, out var data) && data is { Length: > 0 }
            ? data
            : throw new ScriptException($"The font {typeface.FamilyName} has no {tag} table; use a TrueType (glyf) font.");
    }

    // The contours of a glyph in font units; composite glyphs are flattened into their components' contours.
    private Point[][] Outline(ushort glyph)
    {
        if (outlines.TryGetValue(glyph, out var cached))
        {
            return cached;
        }

        var start = longOffsets ? ReadOffset(glyph) : UInt16(loca, glyph * 2) * 2;
        var end = longOffsets ? ReadOffset(glyph + 1) : UInt16(loca, (glyph + 1) * 2) * 2;
        var contours = end <= start ? [] : Int16(glyf, start) >= 0 ? SimpleGlyph(start) : CompositeGlyph(start);
        outlines[glyph] = contours;
        return contours;
    }

    private int ReadOffset(int index) => (loca[index * 4] << 24) | (loca[(index * 4) + 1] << 16) | (loca[(index * 4) + 2] << 8) | loca[(index * 4) + 3];

    private Point[][] SimpleGlyph(int offset)
    {
        var contourCount = Int16(glyf, offset);
        var ends = new int[contourCount];
        for (var i = 0; i < contourCount; i++)
        {
            ends[i] = UInt16(glyf, offset + 10 + (2 * i));
        }

        var pointCount = contourCount == 0 ? 0 : ends[^1] + 1;
        var position = offset + 10 + (2 * contourCount);
        position += 2 + UInt16(glyf, position);
        var flags = new byte[pointCount];
        for (var i = 0; i < pointCount;)
        {
            var flag = glyf[position++];
            flags[i++] = flag;
            if ((flag & 0x08) != 0)
            {
                for (var repeat = glyf[position++]; repeat > 0; repeat--)
                {
                    flags[i++] = flag;
                }
            }
        }

        var xs = Coordinates(flags, ref position, shortVector: 0x02, sameOrPositive: 0x10);
        var ys = Coordinates(flags, ref position, shortVector: 0x04, sameOrPositive: 0x20);
        var contours = new Point[contourCount][];
        for (int contour = 0, first = 0; contour < contourCount; first = ends[contour] + 1, contour++)
        {
            contours[contour] = [.. Enumerable.Range(first, ends[contour] - first + 1).Select(i => new Point(xs[i], ys[i], (flags[i] & 0x01) != 0))];
        }

        return contours;
    }

    private int[] Coordinates(byte[] flags, ref int position, int shortVector, int sameOrPositive)
    {
        var values = new int[flags.Length];
        var value = 0;
        for (var i = 0; i < flags.Length; i++)
        {
            if ((flags[i] & shortVector) != 0)
            {
                var delta = glyf[position++];
                value += (flags[i] & sameOrPositive) != 0 ? delta : -delta;
            }
            else if ((flags[i] & sameOrPositive) == 0)
            {
                value += Int16(glyf, position);
                position += 2;
            }

            values[i] = value;
        }

        return values;
    }

    private Point[][] CompositeGlyph(int offset)
    {
        var contours = new List<Point[]>();
        var position = offset + 10;
        int flags;
        do
        {
            flags = UInt16(glyf, position);
            var component = (ushort)UInt16(glyf, position + 2);
            position += 4;
            if ((flags & 0x0002) == 0)
            {
                throw new NotSupportedException("Composite glyphs positioned by matching points are not supported.");
            }

            double dx, dy;
            if ((flags & 0x0001) != 0)
            {
                (dx, dy) = (Int16(glyf, position), Int16(glyf, position + 2));
                position += 4;
            }
            else
            {
                (dx, dy) = ((sbyte)glyf[position], (sbyte)glyf[position + 1]);
                position += 2;
            }

            double xx = 1, xy = 0, yx = 0, yy = 1;
            if ((flags & 0x0008) != 0)
            {
                xx = yy = F2Dot14(glyf, position);
                position += 2;
            }
            else if ((flags & 0x0040) != 0)
            {
                (xx, yy) = (F2Dot14(glyf, position), F2Dot14(glyf, position + 2));
                position += 4;
            }
            else if ((flags & 0x0080) != 0)
            {
                (xx, xy, yx, yy) = (F2Dot14(glyf, position), F2Dot14(glyf, position + 2), F2Dot14(glyf, position + 4), F2Dot14(glyf, position + 6));
                position += 8;
            }

            foreach (var contour in Outline(component))
            {
                contours.Add([.. contour.Select(point => new Point((point.X * xx) + (point.Y * yx) + dx, (point.X * xy) + (point.Y * yy) + dy, point.OnCurve))]);
            }
        }
        while ((flags & 0x0020) != 0);

        return [.. contours];
    }

    private readonly record struct Point(double X, double Y, bool OnCurve);
}

/// <summary>
/// Python's random.Random(seed) for a small non-negative seed: MT19937 seeded through init_by_array, random(), and
/// randint(), so the receipts get the same speckle, streaks, and barcodes as the Python script drew.
/// </summary>
internal sealed class PythonRandom
{
    private const int N = 624;
    private const int M = 397;
    private readonly uint[] state = new uint[N];
    private int index = N;

    public PythonRandom(uint seed)
    {
        state[0] = 19650218u;
        for (var i = 1; i < N; i++)
        {
            state[i] = (1812433253u * (state[i - 1] ^ (state[i - 1] >> 30))) + (uint)i;
        }

        var position = 1;
        for (var k = N; k > 0; k--)
        {
            state[position] = (state[position] ^ ((state[position - 1] ^ (state[position - 1] >> 30)) * 1664525u)) + seed;
            if (++position >= N)
            {
                state[0] = state[N - 1];
                position = 1;
            }
        }

        for (var k = N - 1; k > 0; k--)
        {
            state[position] = (state[position] ^ ((state[position - 1] ^ (state[position - 1] >> 30)) * 1566083941u)) - (uint)position;
            if (++position >= N)
            {
                state[0] = state[N - 1];
                position = 1;
            }
        }

        state[0] = 0x80000000u;
    }

    /// <summary>random.random(): a double in [0, 1) from 53 random bits.</summary>
    public double Random()
    {
        var a = Next() >> 5;
        var b = Next() >> 6;
        return ((a * 67108864.0) + b) * (1.0 / 9007199254740992.0);
    }

    /// <summary>random.randint(low, high): high inclusive, by rejection sampling on as many bits as the range needs.</summary>
    public int RandInt(int low, int high)
    {
        // getrandbits(k) for k = range.bit_length() keeps the top k bits of one 32-bit output.
        var range = (uint)(high - low + 1);
        var shift = BitOperations.LeadingZeroCount(range);
        uint value;
        do
        {
            value = Next() >> shift;
        }
        while (value >= range);

        return low + (int)value;
    }

    private uint Next()
    {
        if (index >= N)
        {
            for (var k = 0; k < N; k++)
            {
                var y = (state[k] & 0x80000000u) | (state[(k + 1) % N] & 0x7fffffffu);
                state[k] = state[(k + M) % N] ^ (y >> 1) ^ ((y & 1u) * 0x9908b0dfu);
            }

            index = 0;
        }

        var value = state[index++];
        value ^= value >> 11;
        value ^= (value << 7) & 0x9d2c5680u;
        value ^= (value << 15) & 0xefc60000u;
        value ^= value >> 18;
        return value;
    }
}
