namespace CityCheckup.Core.Tests;

[TestClass]
public sealed class MissingAssetsTests
{
    private static MissingAssets Sample()
    {
        var m = new MissingAssets();
        m.Add("StaticObjectPrefab", "Bridge", MissingKind.Object, new MissingInstance(10, 1, 1, 2, 3, deletable: true));
        m.Add("StaticObjectPrefab", "Bridge", MissingKind.Object, new MissingInstance(11, 1, 4, 5, 6, deletable: false));
        m.Add("StaticObjectPrefab", "Bridge", MissingKind.Object, new MissingInstance(12, 2, 7, 8, 9, deletable: true));
        m.Add("RoadPrefab", "Road", MissingKind.Net, new MissingInstance(20, 1, 0, 0, 0, deletable: false));
        return m;
    }

    [TestMethod]
    public void DeletableIn_ReturnsOnlyDeletableInstancesOfChosenGroups()
    {
        var m = Sample();
        var targets = m.DeletableIn(new[] { "StaticObjectPrefab:Bridge", "RoadPrefab:Road", "StaticObjectPrefab:Bridge", "Unknown:X" });
        CollectionAssert.AreEqual(new[] { 10, 12 }, targets.Select(t => t.EntityIndex).ToArray());
    }
}
