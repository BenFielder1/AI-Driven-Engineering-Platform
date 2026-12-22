using Tevrin.Domain.RepoTools;

namespace Tevrin.UnitTests.RepoTools;

/// <summary>FR-629: <c>outline_file</c>'s declarations with their line numbers, per language (pure rules).</summary>
public class FileOutlineTests
{
    private static string[] Outline(string path, string content) =>
        [.. FileOutline.Of(path, content).Entries.Select(e => $"{e.Line}:{e.Text}")];

    [Fact]
    public void FR629_csharp_types_and_members_are_listed()
    {
        const string source = """
            using System;
            namespace Demo;

            /// <summary>class of things</summary>
            public sealed class Widget(string name)
            {
                private readonly string _name = Trim(name);
                public string Name { get; } = name;
                public void Run()
                {
                    var x = Build(1);
                }
                private static string Trim(string s) => s;
            }

            internal enum Kind { A }
            """;

        Assert.Equal(
            [
                "2:namespace Demo;",
                "5:public sealed class Widget(string name)",
                "8:    public string Name { get; } = name;",
                "9:    public void Run()",
                "13:    private static string Trim(string s) => s;",
                "16:internal enum Kind { A }",
            ],
            Outline("src/Widget.cs", source));
    }

    [Theory]
    [InlineData("a.ts", "import x from 'y';\nexport const a = 1;\nexport default function App() {\n  const inner = 2;\n}\ninterface P {\n}\ntype T = string;\n", "2:export const a = 1;|3:export default function App()|6:interface P|8:type T = string;")]
    [InlineData("a.JSX", "function A() {}\nclass B {\n  render() {}\n}\nmodule.exports = A;\n", "1:function A() {}|2:class B|5:module.exports = A;")]
    [InlineData("a.py", "import os\nLIMIT = 3\nclass A:\n    def run(self):\n        x = 1\nasync def main():\n    pass\nif LIMIT == 3:\n    pass\n", "2:LIMIT = 3|3:class A:|4:    def run(self):|6:async def main():")]
    [InlineData("a.go", "package main\n\ntype S struct {\n\tA int\n}\n\nfunc (s *S) Run() {\n\tvar x int\n}\n", "1:package main|3:type S struct|7:func (s *S) Run()")]
    [InlineData("A.java", "package a;\npublic class A {\n    private int n;\n    public int get() {\n        return n;\n    }\n}\n@interface Marker {}\n", "2:public class A|4:    public int get()|8:@interface Marker {}")]
    [InlineData("a.rs", "use std::io;\npub struct S {\n    n: u8,\n}\nimpl S {\n    pub fn new() -> S {\n        let x = 1;\n    }\n}\nmacro_rules! m {\n}\n", "2:pub struct S|5:impl S|6:    pub fn new() -> S|10:macro_rules! m")]
    [InlineData("a.sql", "-- create table old\ncreate table users (\n  id uuid\n);\nCREATE UNIQUE INDEX ix ON users (id);\nselect 1;\n", "2:create table users (|5:CREATE UNIQUE INDEX ix ON users (id);")]
    [InlineData("a.md", "# Title\ntext\n```sh\n# not a heading\n```\n## Part\n", "1:# Title|6:## Part")]
    [InlineData("a.toml", "[package]\nname = \"x\"\n[[bin]]\n", "1:[package]|3:[[bin]]")]
    [InlineData("a.yaml", "name: x\nservices:\n  web:\n    image: y\n", "2:services:")]
    [InlineData("a.kt", "fun main() {\n}\ndata class P(val a: Int)\n", "1:fun main()|3:data class P(val a: Int)")]
    public void FR629_each_language_lists_its_top_level_declarations(string path, string content, string expected)
    {
        Assert.Equal(expected.Split('|'), Outline(path, content));
    }

    [Fact]
    public void FR629_crlf_and_a_byte_order_mark_do_not_hide_the_first_declaration()
    {
        Assert.Equal(["1:# One", "2:# Two"], Outline("a.md", "\uFEFF# One\r\n# Two\r\n"));
    }

    [Fact]
    public void FR629_a_long_outline_is_cut_and_says_so()
    {
        var content = string.Join('\n', Enumerable.Range(1, 20).Select(n => $"# {n}"));

        var outline = FileOutline.Of("a.md", content, maxEntries: 5);

        Assert.True(outline.Truncated);
        Assert.Equal(5, outline.Entries.Count);
        Assert.False(FileOutline.Of("a.md", content, maxEntries: 20).Truncated);
    }

    [Fact]
    public void FR629_a_hostile_file_is_outlined_quickly()
    {
        var content = string.Join('\n', Enumerable.Repeat("public " + new string('a', 50_000) + " ", 100));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        FileOutline.Of("a.cs", content);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }

    [Fact]
    public void FR629_the_time_limit_stops_an_outline()
    {
        var outline = FileOutline.Of("a.md", string.Join('\n', Enumerable.Repeat("# x", 200)), new JumpingClock());

        Assert.True(outline.Truncated);
        Assert.True(outline.Entries.Count < 200);
    }

    /// <summary>Every reading is a minute after the one before.</summary>
    private sealed class JumpingClock : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp() => _now += 60;
    }
}
