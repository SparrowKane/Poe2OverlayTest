# Glory tracking (from the GameHelper Discord, unverified in this project)

The console's `glory` command reads this layout (read only) to test it.

Posted address and vtable values are for 1.0.1; the exact game build was not given. Image base 0x140000000.

- Player entity +0x58: vector of 16-byte entries `{u16 id; ...; ptr at +0x08}`, sorted by id descending.
  Entry id 0xB6A6 points to the component (the id may change with a patch).
- Component +0x168: MSVC `std::map<u32, ...>`. Node: +0x20 key, +0x28 shared_ptr to the skill object,
  +0x3C u32 current Glory x 100.
- Key = `ActiveSkillDetails.UnknownIdAndEquipmentInfo` (skill +0x40). Examples: Shock and Awe 0x86050040,
  Rain of Steel 0x86080040. A skill usually has two keys (e.g. ...40 and ...42, one per weapon set) with the same value.
- The game rebuilds the map: walk it from the component on every read, never cache node addresses.
- Required Glory: skill stat 0x57B7 (22455), `virtual_amount_of_glory_required`.
- Finding it after a patch: current-value getter 0x141C29A90, vtable 0x1439976C8 slot +0x10 (slot +0x18 returns the max).

Checked against the code: stat 22455 has that name in `data/stat_names.json`, and the key field is at +0x40.
Not checked: the +0x58 vector, component id, map layout, value offset and addresses.
