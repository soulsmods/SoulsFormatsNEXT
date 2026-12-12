# Formats
Basic descriptions are provided below, with more in-depth documentation following.  

Format | Extension | Description
------ | --------- | -----------
ACB | .acb | An asset configuration format used in DS2
BHD5 | .bhd, .bhd5 | The header file for the large primary file archives used by most games
BND3 | .\*bnd | A general-purpose file container used before DS2
BND4 | .\*bnd | A general-purpose file container used since DS2
BTAB | .btab | Controls lightmap atlasing
BTL | .btl | Configures point light sources
BTPB | .btpb | Contains baked light probes for a map
BXF3 | .\*bhd + .\*bdt | Equivalent to BND3 but with a separate header and data file
BXF4 | .\*bhd + .\*bdt | Equivalent to BND4 but with a separate header and data file
CCM | .ccm | Determines font layout and texture mapping
CLM2 | .clm | A FLVER companion format that has something to do with cloth
DCX | .dcx | A simple wrapper for a single compressed file
DRB | .drb | Controls GUI layout and styling
EDD | .edd | An ESD companion format that gives friendly names for various elements
EDGE | .edge | Defines grapple points and hangable edges in Sekiro
EMELD | .eld, .emeld | Stores friendly names for EMEVD events
EMEVD | .evd, .emevd | Event scripts
ENFL | .entryfilelist | Specifies assets to preload when going through a load screen
ESD | .esd | Defines a set of state machines used to control characters, menus, dialog, and/or map events
F2TR | .flver2tri | A FLVER companion format that links the vertices to the FaceGen system
FFXDLSE | .ffx | The particle effect format used in DS2
[FLVER](#flver) | .flv, .flver | FromSoftware's standard 3D model format
FMG | .fmg | A collection of strings with corresponding IDs used for most game text
[FXR2](#fxr2) | .fxr | The particle effect format used by Bloodborne
FXR3 | .fxr | The particle effect format used since DS3
GPARAM | .fltparam, .gparam | A generic graphics configuration format
GRASS | .grass | Specifies meshes for grass to be dynamically placed on
LUAGNL | .luagnl | A list of global variable names for Lua scripts
LUAINFO | .luainfo | Information about AI goals for Lua scripts
MCG | .mcg | A high-level navigation format used in DeS and DS1
MCP | .mcp | Another high-level navigation format used in DeS and DS1
[MSB](#msb) | .msb | The main map format, listing all enemies, collisions, trigger volumes, etc
MTD | .mtd | Defines some material and shader properties; referenced by FLVER materials
NGP | .ngp | The navmesh format used in DS2
NVA | .nva | The navmesh format used in BB, DS3, and Sekiro
NVM | .nvm | The navmesh format used in DeS and DS1
[PARAM](#param) | .param | A generic configuration format
PARAMDEF | .def, .paramdef | A companion format that specifies the format of data in a param
PARAMTDF | .tdf | A companion format that provides friendly names for enumerated types in params
PMDCL | .pmdcl | Places and configures static map decals in DS3
RMB | .rmb | Controller rumble effects for all games
TAE3 | .tae | The animation event format used in DS3
TPF | .tpf | A container for platform-specific texture data


<a name="flver"></a>
## FLVER
Because FLVER's format changed significantly between DeS and DS1, two classes are provided: FLVER0, which handles all FLVERs with versions lower than 0x10000, and FLVER2, which handles versions 0x10000 and above. The IFlver interface can used to simplify operating on both types. Common classes are found in the static class FLVER.

## FXR2

Bloodborne uses FXR header version `2`. Use `FXR2.Read` to load an effect and
`FXR2.Write` to serialize the edited effect, including recalculated pointer and
node tables. The writer preserves record data whose meaning is still unknown.

`FindCalls` selects a call kind and ID. Each call provides its parameters by
zero-based index. Integer and float parameters expose editable values. Type-19
parameters expose parallel time and vector lists, which can be resized for
existing, unshared curves. `GetParameterRole` identifies the verified roles
for the specified call and index.

- Header offsets `0x08`, `0x10`, `0x14`, and `0x18` hold the root node
  pointer (uint64), relocation table offset, relocation count, and node count
  (uint32). The relocation entries are uint64 offsets of pointer slots. A
  separate uint64 node-offset table follows the relocations.
- Root nodes of type `133` and `134` have an internal uint32 effect ID at
  node offset `+0x08`. Call nodes of type `37` and `38` have a call ID
  at `+0x08` and a parameter container pointer at `+0x10`. Parameter nodes
  of type `1` and `7` store an int32 and float32, respectively, at `+0x08`.
- For the M25 torch effect `925073`, changing zero-based fields `5` and `6`
  of root effect call `2117` from `25, 90` to `250, 900` increased visible
  draw distance in-game. The field values are at file offsets `0x5E10` and
  `0x5E20` in that asset. The test changed both fields together, so individual
  roles and units remain undetermined.
- In point-light action `24`, fields `0` and `1` are type-`19` curves.
  The time and value pointers are at node offsets `+0x08` and `+0x10`, and
  the key count is at `+0x18`. Each value consists of four float32s.
  Halving the first three components in both curves dimmed M29d candles
  `929091` and `929096` in-game. Halving the fourth component alone did
  not produce the same result in the candle trial.
- The M24 test cloned common effect `924095` under internal ID `924195` and
  halved the first three components of both light curves. On model
  `m24_00_00_00_009796`, dummy reference `1701` and resident-effect row
  `24015` successfully resolved the dimmed clone in-game. The original
  `701 → 924095` binding was preserved.

The node tags and curve structure are also described in the
[community Bloodborne FXR2 research](https://github.com/xenobyteOG/bbfxrtoxml).

<a name="msb"></a>
## MSB
Each game's MSB is supported in a different class: MSB1 for DS1, MSB2 for DS2 (SotFS only), MSB3 for DS3, and MSBS for Sekiro. MSBD and MSBN provide extremely basic support for DeS and Ninja Blade respectively, but cannot be written. Common features are exposed in the currently very limited IMsb interface.

<a name="param"></a>
## PARAM
Params are commonly represented as a spreadsheet, and indeed FromSoft edits them as such. Each row has a unique ID number (sometimes accidentally *not* unique), a friendly name string (stripped out before release in later games), and a block of undifferentiated cell data.  
Because the param itself provides no metadata about how many cells are in each row, what their types are, what they're named, etc, a paramdef must be supplied to parse it into a usable format. Paramdefs were shipped with DeS, DS1, and BB, but other games must have custom ones made.  
A repository of customized paramdefs for most games in the series can be found [here](https://github.com/soulsmods/Paramdex). XML serialization of paramdefs is provided in the library for your convenience along with the original binary format.  
```cs
// Reading an original paramdefbnd
var paramdefs = new List<PARAMDEF>();
var paramdefbnd = BND3.Read(path);
foreach (BinderFile file in paramdefbnd.Files)
{
	var paramdef = PARAMDEF.Read(file.Bytes);
	paramdefs.Add(paramdef);
}
```
```cs
// Reading custom XML paramdefs
var paramdefs = new List<PARAMDEF>();
foreach (string path in Directory.GetFiles(dir, "*.xml"))
{
	var paramdef = PARAMDEF.XmlDeserialize(path);
	paramdefs.Add(paramdef);
}
```
The recommended method of applying paramdefs to params is to call ApplyParamdefCarefully; it will check the param type, data version, and calculated row size to ensure that a paramdef is valid for that param.  
However, if you need to bypass those checks for whatever reason, you may call ApplyParamdef to apply it unconditionally.  
```cs
// Loading a parambnd
var parms = new Dictionary<string, PARAM>();
var parambnd = BND3.Read(path);
foreach (BinderFile file in parambnd.Files)
{
	string name = Path.GetFileNameWithoutExtension(file.Name);
	var param = PARAM.Read(file.Bytes);
	
	// Recommended method: checks the list for any match, or you can test them one-by-one
	if (param.ApplyParamdefCarefully(paramdefs))
		parms[name] = param;
	
	// Alternative method: applies without any additional verification
	param.ApplyParamdef(paramdefs.Find(def => def.ParamType == param.ParamType));
	parms[name] = param;
}

// Editing param data
PARAM weapons = parms["EquipParamWeapon"];
// Paramdef must be supplied to new rows in order to initialize cells correctly
weapons.Rows.Add(new PARAM.Row(9900000, "My Super Cool Weapon", weapons.AppliedParamdef));
// Be mindful of the correct value type for each cell
weapons[9900000]["weight"].Value = 100f;

// Save each param, then the parambnd
foreach (BinderFile file in parambnd.Files)
{
	string name = Path.GetFileNameWithoutExtension(file.Name);
	if (parms.ContainsKey(name))
		file.Bytes = parms[name].Write();
}
parambnd.Write(path);
```
