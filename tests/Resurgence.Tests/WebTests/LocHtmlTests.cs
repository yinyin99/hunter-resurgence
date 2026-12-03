using Resurgence.Ui;

namespace Resurgence.Tests.WebTests;

public class LocHtmlTests
{
    [Fact]
    public void LineBreaksAndBoldStayAndEverythingElseIsText()
    {
        var html = LocHtml.LineBreaksAndBold("Fields <b>and</b> woods.<br/><script>alert(1)</script><img src=x onerror=y><b onclick=\"z\">x</b> a & b, \"q\" &lt;b&gt;");
        Assert.Equal("Fields <b>and</b> woods.<br/>&lt;script&gt;alert(1)&lt;/script&gt;&lt;img src=x onerror=y&gt;&lt;b onclick=&quot;z&quot;&gt;x</b> a &amp; b, &quot;q&quot; &amp;lt;b&amp;gt;", html.Value);
    }
}
