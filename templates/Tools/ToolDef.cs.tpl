// Insert inside ToolCatalog.All in Data/ToolDef.cs.
new ToolDef
{
    Id = "sample-lines", Name = "行数统计", Group = ToolGroup.Utility,
    Desc = "统计文本行数，可选择是否包含空行。",
    Glyph = "\uE8EF", Page = typeof(SampleToolPage)
},
