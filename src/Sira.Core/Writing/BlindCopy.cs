using Sira.Core.Parsing;
using Sira.Core.Reading;
using Sira.Core.Text;

namespace Sira.Core.Writing;

/// <summary>
/// The CV for blind hiring: set again word by word, without the name, the photo, the contact and personal details. They
/// are not covered with a bar in the original, where they could be copied from underneath. They are not in the file.
/// </summary>
public static class BlindCopy
{
    public const string Gone = "█";

    private static readonly Rgb Ink = new(0.08, 0.15, 0.3);
    private static readonly Rgb Bar = new(0.78, 0.82, 0.87);

    /// <summary>The same lines with the words that say who it is replaced by a block, for everything that is sent as text.</summary>
    public static ReadDocument Hide(ReadDocument document, Cv cv)
    {
        var marks = cv.Contact.At.Concat(cv.Personal.Select(p => p.At)).ToLookup(m => m.Line);
        var isName = NameOf(cv);
        return document with
        {
            Lines = [.. document.Lines.Select(line => line with
            {
                Words = [.. line.Words.Select((w, i) => line.Hidden is null && !marks[line.Id].Any(m => m.From <= i && m.To >= i) && !isName(w.Text) ? w : w with { Text = Gone })],
            })],
            Plain = [],
            Pictures = [],
            Findings = [],
        };
    }

    /// <summary>What was understood of the CV, without the person. The document goes with it, see above.</summary>
    public static Cv Hide(Cv cv)
    {
        var isName = NameOf(cv);
        string Text(string text) => string.Join(' ', text.Split(' ').Select(w => isName(w) ? Gone : w));
        return cv with
        {
            Contact = new Contact(),
            Personal = [],
            Jobs = [.. cv.Jobs.Select(j => j with { Title = Text(j.Title), Employer = Text(j.Employer), Location = j.Location is null ? null : Text(j.Location) })],
            Education = [.. cv.Education.Select(e => e with { Text = Text(e.Text) })],
            Notice = cv.Notice is null ? null : cv.Notice with { Text = Text(cv.Notice.Text) },
        };
    }

    /// <summary>"Huda built the archive": a part of the name in the middle of the text gives the person away as well.</summary>
    private static Func<string, bool> NameOf(Cv cv)
    {
        var names = Tokenizer.Tokenize(cv.Contact.Name).Select(t => t.Text).Where(t => t.Length > 2).ToHashSet();
        return word => names.Count > 0 && Tokenizer.Tokenize(word).Any(t => names.Contains(t.Text));
    }

    public static byte[] Draw(ReadDocument document, Cv cv)
    {
        var hidden = Hide(document, cv);
        PdfCanvas? canvas = null;
        try
        {
            for (var p = 0; p < document.Pages.Count; p++)
            {
                var size = document.Pages[p];
                if (canvas is null) canvas = new PdfCanvas(cv.Arabic ? Typeface.Arabic : Typeface.Sans, size.Width, size.Height);
                else canvas.NewPage(size.Width, size.Height);
                foreach (var picture in document.Pictures.Where(x => x.Page == p && x.Box.H > 0))
                {
                    canvas.Rect(picture.Box.X, picture.Box.Y, picture.Box.W, picture.Box.H, Bar);
                }
                foreach (var line in hidden.Lines.Where(l => l.Page == p && l.Hidden is null))
                {
                    if (line.Bullet) canvas.Text("•", line.Rtl ? line.Box.Right + 5 : line.Box.X - 9, line.Box.Y + 0.76 * line.Box.H, line.Size, false, Ink);
                    foreach (var word in line.Words) Word(canvas, word, line);
                }
            }
            return canvas!.Build();
        }
        finally
        {
            canvas?.Dispose();
        }
    }

    private static void Word(PdfCanvas canvas, Word word, Line line)
    {
        var box = word.Box;
        if (word.Text == Gone)
        {
            canvas.Rect(box.X, box.Y + 0.1 * box.H, box.W, 0.72 * box.H, Bar);
            return;
        }
        // The letters of another typeface are wider or narrower; the word has to fit where the old one stood.
        var size = Math.Min(line.Size, 40);
        var width = canvas.Measure(word.Text, size, line.Bold);
        if (width > box.W && box.W > 0) size = Math.Max(size * box.W / width, 0.75 * size);
        canvas.Text(word.Text, Normal.HasArabic(word.Text) ? box.Right : box.X, box.Y + 0.76 * box.H, size, line.Bold, Ink, Normal.HasArabic(word.Text));
    }
}
