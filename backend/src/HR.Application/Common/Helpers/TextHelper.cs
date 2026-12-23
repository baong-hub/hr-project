namespace HR.Application.Common.Helpers;

public static class TextHelper
{
    /// <summary>
    /// Trả giá trị đầu tiên có nội dung (bỏ qua null, "" và chỉ khoảng trắng).
    /// Thay cho chuỗi toán tử <c>??</c>, vốn không lùi qua chuỗi rỗng (BUG-JOB-06, BUG-VIO-03).
    /// </summary>
    public static string? FirstNonBlank(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }
}
