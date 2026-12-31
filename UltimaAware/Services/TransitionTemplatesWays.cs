using System.Globalization;
using System.Text;

namespace UltimaAware.Services;

/// <summary>Writes commented 2-way and 3-way transition templates with one 3x3 diagram PNG per rule.</summary>
internal static class TransitionTemplatesWays
{
    private const int CellSize = 60;
    private const int DiagramSize = CellSize * 3;
    private const int EdgeWidth = 2;
    private const int CenterFrameWidth = 6;

    private sealed record TemplateRule(int[] Ids, int[] Order);

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly (byte R, byte G, byte B)[] LetterColors = [(80, 170, 80), (255, 20, 200), (60, 120, 255)];

    private static readonly (string Name, string Kind, string Screen, int[] Cells)[] Shapes2 =
    [
        ("Edge North", "FLAT EDGE", "a straight edge at the TOP-RIGHT", [0, 1, 2]),
        ("Edge East", "FLAT EDGE", "a straight edge at the BOTTOM-RIGHT", [2, 5, 8]),
        ("Edge South", "FLAT EDGE", "a straight edge at the BOTTOM-LEFT", [6, 7, 8]),
        ("Edge West", "FLAT EDGE", "a straight edge at the TOP-LEFT", [0, 3, 6]),
        ("Corner NW", "SMALL CORNER", "one small bit at the TOP point", [0]),
        ("Corner NE", "SMALL CORNER", "one small bit at the RIGHT point", [2]),
        ("Corner SE", "SMALL CORNER", "one small bit at the BOTTOM point", [8]),
        ("Corner SW", "SMALL CORNER", "one small bit at the LEFT point", [6]),
        ("Big Corner NW", "BIG CORNER", "an L-shape along the TOP-LEFT and TOP-RIGHT edges", [0, 1, 2, 3, 6]),
        ("Big Corner NE", "BIG CORNER", "an L-shape along the TOP-RIGHT and BOTTOM-RIGHT edges", [0, 1, 2, 5, 8]),
        ("Big Corner SE", "BIG CORNER", "an L-shape along the BOTTOM-RIGHT and BOTTOM-LEFT edges", [2, 5, 6, 7, 8]),
        ("Big Corner SW", "BIG CORNER", "an L-shape along the BOTTOM-LEFT and TOP-LEFT edges", [0, 3, 6, 7, 8]),
    ];

    private static readonly Dictionary<string, string> DrawerNames = new()
    {
        ["Edge South"] = "NS", ["Edge North"] = "SN", ["Edge East"] = "WE", ["Edge West"] = "EW",
        ["Big Corner SE"] = "NWA", ["Big Corner NW"] = "SEA", ["Big Corner SW"] = "NEA", ["Big Corner NE"] = "SWA",
        ["Corner NW"] = "NWB", ["Corner SE"] = "SEB", ["Corner NE"] = "NEB", ["Corner SW"] = "SWB",
    };

    private static readonly (string Name, string Screen, int[] Cells)[] Sides =
    [
        ("North", "TOP-RIGHT edge", [0, 1, 2]),
        ("East", "BOTTOM-RIGHT edge", [2, 5, 8]),
        ("South", "BOTTOM-LEFT edge", [6, 7, 8]),
        ("West", "TOP-LEFT edge", [0, 3, 6]),
    ];

    public static string RunTwoWay(string terrainXmlPath, int terrainA, int terrainB, string outputFolderPath) =>
        Run(terrainXmlPath, [terrainA, terrainB], outputFolderPath, names =>
        {
            string a = names[0], b = names[1];
            var letters = new Dictionary<int, string> { [terrainA] = "A", [terrainB] = "B" };
            var sb = new StringBuilder();
            var rules = new List<TemplateRule>();
            string safeA = TransitionTemplate.CommentSafe(a), safeB = TransitionTemplate.CommentSafe(b);
            Intro(sb, $"2-WAY TEMPLATE: {safeA} meets {safeB}. There are 12 rules, all for {safeA} squares (A is always the middle square).",
                $"    A = {safeA}\n    B = {safeB}");
            foreach (var (name, kind, screen, cells) in Shapes2)
            {
                var ids = Enumerable.Range(0, 9).Select(i => cells.Contains(i) ? terrainB : terrainA).ToArray();
                Rule(sb, rules, $"{a} to {b} - {name}",
                    $"{kind}  ({safeA} square with {safeB} next to it)  [MapCreator drawer name: {DrawerNames[name]}]", ids, letters,
                    [
                        $"THE SQUARE IN [ ] IS {safeA.ToUpperInvariant()} (A).",
                        $"{safeB.ToUpperInvariant()} (B) is next to it: {screen}.",
                        $"FIND A TILE THAT IS: mostly {safeA}, with {safeB} showing: {screen}.",
                    ]);
            }
            var fileName = $"{MapCreatorXml.SafeFileName(a)} 2-way {MapCreatorXml.SafeFileName(b)} TEMPLATE.xml";
            return (fileName, sb, rules);
        });

    public static string RunThreeWay(string terrainXmlPath, int terrainA, int terrainB, int terrainC, string outputFolderPath) =>
        Run(terrainXmlPath, [terrainA, terrainB, terrainC], outputFolderPath, names =>
        {
            string a = names[0], b = names[1], c = names[2];
            var letters = new Dictionary<int, string> { [terrainA] = "A", [terrainB] = "B", [terrainC] = "C" };
            var sb = new StringBuilder();
            var rules = new List<TemplateRule>();
            string safeA = TransitionTemplate.CommentSafe(a), safeB = TransitionTemplate.CommentSafe(b), safeC = TransitionTemplate.CommentSafe(c);
            Intro(sb, $"3-WAY TEMPLATE: {safeA} is in the middle. {safeB} and {safeC} are both next to it. There are 12 rules.",
                $"    A = {safeA}   (this is the ground in the middle [ ])\n    B = {safeB}\n    C = {safeC}\n" +
                $"  If two edges touch at a corner square, that corner square is B ({safeB}).\n" +
                $"  Want {safeB} or {safeC} in the middle instead? Run the tool again and put that ground first (as A).");
            for (var i = 0; i < 4; i++)
            {
                foreach (var j in (int[])[(i + 2) % 4, (i + 1) % 4, (i + 3) % 4])
                {
                    var side1 = Sides[i];
                    var side2 = Sides[j];
                    var ids = Enumerable.Range(0, 9).Select(k => side1.Cells.Contains(k) ? terrainB
                        : side2.Cells.Contains(k) ? terrainC : terrainA).ToArray();
                    var kind = j == (i + 2) % 4 ? "TWO EDGES ACROSS FROM EACH OTHER" : "TWO EDGES NEXT TO EACH OTHER (an L-shape)";
                    Rule(sb, rules, $"{a} with {b} {side1.Name} and {c} {side2.Name}", kind, ids, letters,
                        [
                            $"THE SQUARE IN [ ] IS {safeA.ToUpperInvariant()} (A).",
                            $"{safeB.ToUpperInvariant()} (B) is on the {side1.Screen}.",
                            $"{safeC.ToUpperInvariant()} (C) is on the {side2.Screen}.",
                            $"FIND A TILE THAT IS: mostly {safeA}, with {safeB} along the {side1.Screen} and {safeC} along the {side2.Screen}.",
                        ]);
                }
            }
            var fileName = $"{MapCreatorXml.SafeFileName(a)} 3-way {MapCreatorXml.SafeFileName(b)} {MapCreatorXml.SafeFileName(c)} TEMPLATE.xml";
            return (fileName, sb, rules);
        });

    private static string Run(string terrainXmlPath, int[] ids, string outputFolderPath,
        Func<string[], (string FileName, StringBuilder Xml, List<TemplateRule> Rules)> build)
    {
        PathGuard.RequireFullyQualified(terrainXmlPath);
        PathGuard.RequireFullyQualified(outputFolderPath);
        if (!File.Exists(terrainXmlPath))
            return "Terrain.xml not found: " + terrainXmlPath;
        var folderProblem = MapCreatorXml.OutputFolderProblem(outputFolderPath);
        if (folderProblem is not null)
            return folderProblem;

        try
        {
            var names = TransitionTemplate.LoadTerrainNames(terrainXmlPath);
            foreach (var id in ids)
            {
                if (!names.ContainsKey(id))
                    return $"Terrain ID {id} is not in Terrain.xml.";
            }
            if (ids.Distinct().Count() != ids.Length)
                return "Terrain IDs must all be different.";

            var (fileName, xml, rules) = build(ids.Select(id => names[id]).ToArray());
            return Write(outputFolderPath, fileName, xml, rules);
        }
        catch (Exception ex) when (MapSource.IsReadError(ex))
        {
            return "Template not written: " + ex.Message;
        }
    }

    private static void Intro(StringBuilder sb, string title, string legend)
    {
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
        sb.AppendLine("<!--");
        sb.AppendLine("  " + title);
        sb.AppendLine();
        sb.AppendLine("  THE LETTERS (they mean the same thing in the whole file):");
        sb.AppendLine(legend);
        sb.AppendLine();
        sb.AppendLine("  WHAT YOU DO, ONE RULE AT A TIME:");
        sb.AppendLine("  1. Look at the little 3x3 picture. It is 9 squares of ground.");
        sb.AppendLine("  2. The letter in [ ] is the ONE square you are making a tile for.");
        sb.AppendLine("  3. Find a land tile (in Fiddler) that looks like the description under the picture.");
        sb.AppendLine("  4. Type that tile's number where it says REPLACE_ME in the MapTile line.");
        sb.AppendLine("  5. The StaticTile line is optional (an extra item on top). Do not want one? Delete that line.");
        sb.AppendLine("  6. Do not need a rule? Delete the whole rule.");
        sb.AppendLine();
        sb.AppendLine("  ONE THING TO KNOW: the map is turned on your screen.");
        sb.AppendLine("  The top of the picture is MAP NORTH. On your screen, MAP NORTH is the TOP-RIGHT.");
        sb.AppendLine("  Every rule tells you where things are on your SCREEN, so you can ignore map directions.");
        sb.AppendLine("-->");
        sb.AppendLine("<Trans>");
    }

    private static void Rule(StringBuilder sb, List<TemplateRule> rules, string description, string title, int[] ids,
        Dictionary<int, string> letters, string[] lines)
    {
        string L(int cell) => letters[ids[cell]];
        rules.Add(new TemplateRule(ids, letters.OrderBy(k => k.Value, StringComparer.Ordinal).Select(k => k.Key).ToArray()));
        sb.AppendLine("  <!--");
        sb.AppendLine("  ==================================================");
        sb.AppendLine(Invariant, $"  RULE {rules.Count} of 12: {title}");
        sb.AppendLine("  ==================================================");
        sb.AppendLine(Invariant, $"        {L(0)}   {L(1)}   {L(2)}");
        sb.AppendLine(Invariant, $"        {L(3)}  [{L(4)}]  {L(5)}");
        sb.AppendLine(Invariant, $"        {L(6)}   {L(7)}   {L(8)}");
        sb.AppendLine();
        foreach (var line in lines)
            sb.AppendLine("  " + line);
        sb.AppendLine();
        sb.AppendLine("  THE TILE IS A DIAMOND. Go around it. Each part must be:");
        sb.AppendLine(Invariant, $"    TOP point:         {L(0)}");
        sb.AppendLine(Invariant, $"    TOP-RIGHT edge:    {L(1)}");
        sb.AppendLine(Invariant, $"    RIGHT point:       {L(2)}");
        sb.AppendLine(Invariant, $"    BOTTOM-RIGHT edge: {L(5)}");
        sb.AppendLine(Invariant, $"    BOTTOM point:      {L(8)}");
        sb.AppendLine(Invariant, $"    BOTTOM-LEFT edge:  {L(7)}");
        sb.AppendLine(Invariant, $"    LEFT point:        {L(6)}");
        sb.AppendLine(Invariant, $"    TOP-LEFT edge:     {L(3)}");
        sb.AppendLine(Invariant, $"    CENTER of tile:    {L(4)}   (this is the [ ] square)");
        sb.AppendLine("  (Use the A/B/C letters from the top of the file.)");
        sb.AppendLine("  Put the tile number in the MapTile line below.");
        sb.AppendLine("  -->");
        sb.AppendLine(Invariant, $"  <TransInfo Description=\"{TransitionTemplate.AttributeSafe(description)}\" HashKey=\"{MapCreatorXml.BuildKey(ids)}\">");
        sb.AppendLine("    <MapTiles>");
        sb.AppendLine("      <MapTile TileID=\"REPLACE_ME\" AltIDMod=\"0\" />");
        sb.AppendLine("    </MapTiles>");
        sb.AppendLine("    <StaticTiles>");
        sb.AppendLine("      <StaticTile TileID=\"REPLACE_ME\" />");
        sb.AppendLine("    </StaticTiles>");
        sb.AppendLine("  </TransInfo>");
        sb.AppendLine();
    }

    private static string Write(string outputFolder, string fileName, StringBuilder xml, List<TemplateRule> rules)
    {
        xml.AppendLine("</Trans>");
        var folder = Path.Combine(outputFolder, "XMLFacetData", "Custom", "Transitions");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, fileName);
        File.WriteAllText(file, xml.ToString(), new UTF8Encoding(false));
        var diagrams = Path.Combine(outputFolder, "diagrams");
        WriteDiagrams(diagrams, rules);
        var installPath = Path.Combine(outputFolder, "INSTALL.md");
        File.WriteAllText(installPath,
            "# Template only\nNOT ready to use. Fill in every REPLACE_ME, then validate the XML before copying into MapCreator.\n");

        var text = new StringBuilder();
        for (int n = 0; n < rules.Count; n++)
        {
            var rule = rules[n];
            string Row(int r) => string.Concat(Enumerable.Range(r * 3, 3).Select(c => "ABC"[LetterIndex(rule, c)]));
            text.AppendLine(Invariant, $"rule {n + 1:00}: {Row(0)} / {Row(1)} / {Row(2)}  HashKey {MapCreatorXml.BuildKey(rule.Ids)}  picture: rule_{n + 1:00}.png");
        }
        var rulesTextPath = Path.Combine(diagrams, "rules.txt");
        File.WriteAllText(rulesTextPath,
            "TEXT VERSION OF THE PICTURES. Rows are top / middle / bottom of the 3x3 (top = MAP NORTH). Letters are A/B/C from the top of the XML. Middle letter of the middle row is the square being made.\r\n" + text);
        return $"Wrote template with {rules.Count} rules:\n{file}\nDiagrams (pink = B, one PNG per rule):\n{diagrams}\nText version of every picture:\n{rulesTextPath}\nInstall note:\n{installPath}\n\nRULES (3x3 as top / middle / bottom):\n{text}\nNEXT: replace every REPLACE_ME with a land tile ID, then validate the XML. Originals were not touched.";
    }

    private static int LetterIndex(TemplateRule rule, int cell) => Math.Max(0, Array.IndexOf(rule.Order, rule.Ids[cell]));

    private static void WriteDiagrams(string folder, List<TemplateRule> rules)
    {
        Directory.CreateDirectory(folder);
        for (int n = 0; n < rules.Count; n++)
            PngImageWriter.SaveRgbaAsPng(DrawDiagram(rules[n]), DiagramSize, DiagramSize,
                Path.Combine(folder, string.Create(Invariant, $"rule_{n + 1:00}.png")));

        File.WriteAllText(Path.Combine(folder, "README.txt"),
            "rule_NN.png = the 3x3 picture of rule NN. GREEN = A (middle ground). PINK = B. BLUE = C. White frame = the [ ] square.\r\n" +
            "Top of each picture is MAP NORTH. ins*/outs* PNGs are the original reference diagrams (copied, unchanged).\r\n");
        foreach (var sub in (string[])["ins", "outs"])
        {
            var source = Path.Combine(AppContext.BaseDirectory, "Diagrams", sub);
            if (!Directory.Exists(source))
                continue;
            foreach (var png in Directory.GetFiles(source, "*.png"))
                File.Copy(png, Path.Combine(folder, Path.GetFileName(png)), true);
        }
    }

    private static byte[] DrawDiagram(TemplateRule rule)
    {
        var rgba = new byte[DiagramSize * DiagramSize * 4];
        for (int y = 0; y < DiagramSize; y++)
        {
            for (int x = 0; x < DiagramSize; x++)
            {
                int cell = y / CellSize * 3 + x / CellSize;
                int cx = x % CellSize, cy = y % CellSize;
                var color = LetterColors[LetterIndex(rule, cell)];
                if (cell == 4 && IsBorder(cx, cy, CenterFrameWidth))
                    color = (255, 255, 255);
                else if (IsBorder(cx, cy, EdgeWidth))
                    color = (0, 0, 0);

                int o = (y * DiagramSize + x) * 4;
                rgba[o] = color.R;
                rgba[o + 1] = color.G;
                rgba[o + 2] = color.B;
                rgba[o + 3] = 255;
            }
        }
        return rgba;
    }

    private static bool IsBorder(int x, int y, int width) =>
        x < width || y < width || x >= CellSize - width || y >= CellSize - width;
}
