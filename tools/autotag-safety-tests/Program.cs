using Policy = VKiPT.Utilities.AutoTagOwnershipPolicy;

static void Check(bool value, string description)
{
    if (!value) throw new Exception("FAIL " + description);
    Console.WriteLine("PASS " + description);
}
static Policy.Entry Entry(string id, string type, string state, string coverage)
    => new Policy.Entry { UniqueId = id, TypeId = type, Fingerprint = Policy.Digest(new [] { state }), Coverage = coverage };
static Policy.Group Group(string view, bool dimension, params Policy.Entry[] entries)
    => new Policy.Group { ViewId = view, Dimension = dimension, Entries = entries.ToList() };

var tag = Entry("tag-unique", "symbol-unique", "head, elbow, text, orientation, refs", "T:pipe-A");
var shelf = Entry("shelf-unique", "style-unique", "geometry", "");
var group = Group("view-A", false, tag, shelf);
var encoded = Policy.Serialize(group);
Check(Policy.GroupMatches(group, Policy.Parse(encoded)), "group ownership roundtrip preserves tag and shelves");
Check(Policy.GroupMatches(group, Group("view-A", false, shelf, tag)), "same group ownership independent of row ordering");
Check(!Policy.GroupMatches(group, Group("view-B", false, tag, shelf)), "copied view cannot inherit ownership");
Check(!Policy.GroupMatches(group, Group("view-A", false, Entry("new-tag", tag.TypeId, "head, elbow, text, orientation, refs", tag.Coverage), shelf)), "copied or recycled element identity rejected");
Check(!Policy.GroupMatches(group, Group("view-A", false, Entry(tag.UniqueId, "new-type", "head, elbow, text, orientation, refs", tag.Coverage), shelf)), "changed tag type rejected");
Check(!Policy.GroupMatches(group, Group("view-A", false, Entry(tag.UniqueId, tag.TypeId, "changed head", tag.Coverage), shelf)), "moved or edited tag rejected");
Check(!Policy.GroupMatches(group, Group("view-A", false, tag, Entry(shelf.UniqueId, shelf.TypeId, "changed geometry", ""))), "changed shelf protects whole annotation group");
Check(!Policy.GroupMatches(group, Group("view-A", false, tag)), "missing shelf protects whole group");
Check(!Policy.GroupMatches(group, Group("view-A", false, Entry(tag.UniqueId, tag.TypeId, "head, elbow, text, orientation, refs", "T:pipe-B"), shelf)), "changed target cannot match ownership");
Check(!Group("view-A", false, shelf).Valid, "standalone shelf without owned mark is not deletable");
Check(!Group("view-A", false, tag, tag).Valid, "duplicate annotation identity invalidates ownership");
Check(Policy.Parse("12345;12346") == null, "legacy numeric ids are not ownership");
Check(Policy.Parse(encoded.Replace("v1;", "v7;")) == null && Policy.Parse("v1;x;T;x") == null, "unknown version or malformed record fails closed");
var dim = Entry("dimension-unique", "dimension-type", "line, text, refs", "D:x:pipe-A:wall");
Check(Policy.GroupMatches(Group("view-A", true, dim), Policy.Parse(Policy.Serialize(Group("view-A", true, dim)))), "dimension ownership roundtrip");
Check(!Policy.GroupMatches(Group("view-A", true, dim), Group("view-A", false, dim)), "mark/dimension command scopes independent");
Check(!Group("view-A", true, dim, shelf).Valid, "dimension group cannot accidentally contain shelf");
Check(Policy.Covers(new [] { "T:pipe-A", "T:pipe-B" }, new [] { "T:pipe-B", "T:pipe-A", "T:pipe-C" }), "all previous mark targets recreated with optional additional annotations");
Check(!Policy.Covers(new [] { "T:pipe-A", "T:pipe-B" }, new [] { "T:pipe-A", "T:pipe-C" }), "same annotation count with missing original target rejected");
Check(!Policy.Covers(new [] { "D:x:pipe-A:wall" }, new [] { "D:y:pipe-A:wall" }), "different dimension direction cannot replace old chain");
Check(!Policy.Covers(new [] { "D:x:pipe-A:wall" }, new [] { "D:x:pipe-A:grid" }), "different support reference cannot silently replace old chain");
Check(!Policy.Covers(new [] { "T:pipe-A", "T:pipe-A" }, new [] { "T:pipe-A" }), "coverage multiplicity is preserved");
Check(Policy.Covers(new [] { "T:pipe-A", "" }, new [] { "T:pipe-A" }), "shelf lines covered by group, semantic coverage by mark");
Check(Policy.ExactDelete(new [] { 1, 2 }, new [] { 2, 1 }), "exact deletion IDs may differ in order");
Check(!Policy.ExactDelete(new [] { 1, 2 }, new [] { 1, 2, 3 }), "cascade deletion of unexpected element rejected");
Check(!Policy.ExactDelete(new [] { 1, 2 }, new [] { 1 }), "partial deletion rejected");
Check(Policy.Digest(new [] { "a", "bc" }) != Policy.Digest(new [] { "ab", "c" }), "state fingerprint fields are unambiguous");
var roster = new Dictionary<long,string> { [1]="tag-unique", [2]="manual-dim" };
Check(Policy.ExactIdentities(roster,new Dictionary<long,string>{ [2]="manual-dim",[1]="tag-unique" }), "full annotation roster order-independent");
Check(!Policy.ExactIdentities(roster,new Dictionary<long,string>{ [1]="tag-unique",[2]="recycled-dim" }), "full annotation roster detects recycled numeric identity");
Check(!Policy.ExactIdentities(roster,new Dictionary<long,string>{ [1]="tag-unique",[2]="manual-dim",[3]="unexpected" }), "full roster detects unplanned annotation");
Check(!Policy.ExactIdentities(roster,new Dictionary<long,string>{ [1]="tag-unique" }), "full roster detects lost protected annotation");
