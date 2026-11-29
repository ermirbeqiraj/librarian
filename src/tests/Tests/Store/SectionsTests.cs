using Application.Handlers.Store;

namespace Tests.Store;

public sealed class SectionsTests
{
    [Fact]
    public void A_markdown_line_with_hashes_opens_a_section()
    {
        var sections = Sections.FromMarkdown("# Invoice\n\nACME\n\n# Details\n\nTotal 10\n");
        Assert.Equal(2, sections.Count);
        Assert.Equal(("Invoice", "ACME"), sections[0]);
        Assert.Equal(("Details", "Total 10"), sections[1]);
    }

    [Fact]
    public void A_repeated_heading_does_not_open_a_new_section()
    {
        var sections = Sections.FromMarkdown("# A\n\none\n\n# A\n\ntwo\n");
        var section = Assert.Single(sections);
        Assert.Equal("A", section.Heading);
        Assert.Equal("one\n\n# A\n\ntwo", section.Text);
    }

    [Fact]
    public void A_short_document_without_headings_is_one_section()
    {
        var sections = Sections.FromMarkdown("just\n\ntext\n");
        var section = Assert.Single(sections);
        Assert.Equal("", section.Heading);
        Assert.Equal("just\n\ntext", section.Text);
    }

    [Fact]
    public void Image_lines_are_dropped()
    {
        var sections = Sections.FromMarkdown("# A\n\n![alt](img.png)\n\ntext\n");
        var section = Assert.Single(sections);
        Assert.Equal("text", section.Text);
    }

    [Fact]
    public void A_table_is_its_own_section_whole_with_the_heading_kept()
    {
        var table = "| Voce | Importo |\n| --- | --- |\n| Bonus | -15,81 € |\n| Altro | 12,00 € |";
        var sections = Sections.FromMarkdown("# Scontrino\n\nintro prose\n\n" + table + "\n\nafter the table\n");
        Assert.Equal(3, sections.Count);
        Assert.All(sections, s => Assert.Equal("Scontrino", s.Heading));
        Assert.Equal("intro prose", sections[0].Text);
        Assert.Equal(table, sections[1].Text);
        Assert.Equal("after the table", sections[2].Text);
    }

    [Fact]
    public void Prose_blocks_group_up_to_the_limit_and_are_never_cut()
    {
        var block = new string('a', 900);
        var second = new string('b', 900);
        var third = new string('c', 900);
        var sections = Sections.FromMarkdown($"# A\n\n{block}\n\n{second}\n\n{third}\n");
        Assert.Equal(2, sections.Count);
        Assert.Equal($"{block}\n\n{second}", sections[0].Text);
        Assert.Equal(third, sections[1].Text);
    }

    [Fact]
    public void A_single_block_over_the_limit_is_one_section_of_its_own()
    {
        var block = new string('x', Sections.ProseLimit + 500);
        var sections = Sections.FromMarkdown($"# A\n\n{block}\n");
        var section = Assert.Single(sections);
        Assert.Equal(block, section.Text);
    }

    [Fact]
    public void A_heading_with_no_content_carries_no_section()
    {
        var sections = Sections.FromMarkdown("# Elementi informativi\n\n# Informazioni storiche\n\nsome content\n");
        var section = Assert.Single(sections);
        Assert.Equal("Informazioni storiche", section.Heading);
        Assert.Equal("some content", section.Text);
    }

    [Fact]
    public void The_split_of_a_long_run_keeps_the_heading_on_every_section()
    {
        var blocks = string.Join("\n\n", Enumerable.Repeat(new string('y', 900), 4));
        var sections = Sections.FromMarkdown($"# A\n\n{blocks}\n");
        Assert.Equal(2, sections.Count);
        Assert.All(sections, s => Assert.Equal("A", s.Heading));
        Assert.Contains(new string('y', 900) + "\n\n" + new string('y', 900), sections[0].Text);
    }
}
