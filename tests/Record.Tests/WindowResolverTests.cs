using Record.Capture;
using Xunit;

namespace Record.Tests
{
    public class WindowResolverTests
    {
        [Theory]
        [InlineData(@"C:\work\見積.xlsx", "見積.xlsx", @"C:\work\見積.xlsx")]
        [InlineData("https://contoso.sharepoint.com/sites/a/Shared%20Documents/%E8%A6%8B%E7%A9%8D.xlsx", "見積.xlsx", "https://contoso.sharepoint.com/sites/a/Shared%20Documents/%E8%A6%8B%E7%A9%8D.xlsx")]
        [InlineData("Book1", "Book1", "")]
        public void Split_full_name(string fullName, string expectedName, string expectedPath)
        {
            string name, path;
            WindowResolver.SplitFullName(fullName, out name, out path);
            Assert.Equal(expectedName, name);
            Assert.Equal(expectedPath, path);
        }
    }
}
