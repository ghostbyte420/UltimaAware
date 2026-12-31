namespace UltimaAware.Services;

/// <summary>Says which bodies and actions exist, so a caller does not have to guess numbers.</summary>
internal static class AnimationCatalog
{
    /// <summary>Every body in mobtypes.txt, in ID order.</summary>
    public static List<(int Body, string Category, bool IsUop)> GetCatalogedBodies(string mobTypesTxtPath) =>
        [.. MobTypesReader.ReadAll(mobTypesTxtPath).Values
            .OrderBy(e => e.Body)
            .Select(e => (e.Body, e.Type.ToString(), (e.Flags & MobTypesReader.UopBodyFlag) != 0))];

    /// <summary>Actions held by the first archive that has any for this body.</summary>
    public static List<int> GetUopActions(IReadOnlyList<string> uopFilePaths, int body)
    {
        var defined = new List<int>();

        foreach (var path in uopFilePaths)
        {
            if (!File.Exists(path))
                continue;

            var hashes = UopFileReader.ReadEntries(path).Select(e => e.Hash).ToHashSet();
            for (int action = 0; action < AnimationReader.MaxActions; action++)
            {
                if (hashes.Contains(UopHashHelper.HashFileName(AnimationReader.VirtualPath(body, action))))
                    defined.Add(action);
            }

            if (defined.Count > 0)
                break;
        }

        return defined;
    }

    /// <summary>Actions with an index record inside the body's own block of the classic files.</summary>
    public static List<int> GetClassicActions(string uoDirectoryPath, int body)
    {
        var defined = new List<int>();

        var (fileType, resolvedBody) = BodyConverterReader.Resolve(Path.Combine(uoDirectoryPath, "bodyconv.def"), body);
        var idxPath = Path.Combine(uoDirectoryPath, ClassicAnimationReader.FileName(fileType, "idx"));
        if (!File.Exists(idxPath))
            return defined;

        var (firstRecord, actionCount) = ClassicAnimationReader.BodyBlock(fileType, resolvedBody);
        for (int action = 0; action < actionCount; action++)
        {
            long record = firstRecord + (action * (long)AnimationReader.StoredDirections);
            if (record <= int.MaxValue && MulIdxReader.ReadEntryAt(idxPath, (int)record) is not null)
                defined.Add(action);
        }

        return defined;
    }
}
