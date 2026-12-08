namespace DCMS.Application.Common;

// Reads a VND amount in Vietnamese words for the "Số tiền (viết bằng chữ)" line of a receipt (Mẫu 01-TT).
// 105 000 → "Một trăm linh năm nghìn đồng"; 1 000 000 005 → "Một tỷ không trăm linh năm đồng".
public static class VietnameseAmountWords
{
    private static readonly string[] Digits = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];
    private static readonly string[] Groups = ["", "nghìn", "triệu", "tỷ", "nghìn tỷ", "triệu tỷ", "tỷ tỷ"];

    public static string Vnd(long amount)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        var text = Read(amount);
        return char.ToUpperInvariant(text[0]) + text[1..] + " đồng";
    }

    public static string Read(long number)
    {
        if (number == 0) return Digits[0];
        var groups = new List<int>();
        for (var rest = number; rest > 0; rest /= 1000) groups.Add((int)(rest % 1000));

        var words = new List<string>();
        for (var i = groups.Count - 1; i >= 0; i--)
        {
            if (groups[i] == 0) continue;
            // Every group after the leading one is read in full ("không trăm linh năm").
            words.Add(ReadGroup(groups[i], full: i < groups.Count - 1));
            if (Groups[i].Length > 0) words.Add(Groups[i]);
        }
        return string.Join(' ', words);
    }

    private static string ReadGroup(int value, bool full)
    {
        int hundreds = value / 100, tens = value / 10 % 10, units = value % 10;
        var words = new List<string>();
        if (hundreds > 0 || full) words.Add($"{Digits[hundreds]} trăm");
        if (tens == 0)
        {
            if (units > 0 && words.Count > 0) words.Add("linh");
        }
        else words.Add(tens == 1 ? "mười" : $"{Digits[tens]} mươi");

        if (units > 0)
            words.Add(units switch
            {
                1 when tens >= 2 => "mốt",
                5 when tens >= 1 => "lăm",
                _ => Digits[units],
            });
        return string.Join(' ', words);
    }
}
