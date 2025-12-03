# MatoSimiMaxCartMaker - AtariMax 8Mbit MaxFlash Cartridge Maker

A console application that generates AtariMax 8Mbit MaxFlash cartridge files (.car) from Atari XEX binary files and bank files.

## Features

- Generates 1MB + 16 byte header cartridge files with proper checksum
- Automatically loads mandatory loader bank (bank_00.bnk)
- Fills sequential banks with XEX binary content
- **Two modes of operation:**
  - **Auto-scan mode**: Automatically discovers and loads `*.bnk` files
  - **Manifest mode**: Uses a `.banks` file to precisely control file placement
- **Detailed logging**: All output saved to `MatoSimiMaxCartMaker.log`
- **Multiple files per bank**: Place multiple files in the same bank with offset control
- **Collision detection**: Prevents overwriting existing data
- **Comprehensive bank usage report**: Shows start, length, and end of each file

## Requirements

- .NET 8.0 or higher

## Building

```bash
dotnet build
```

Or open `MatoSimiMaxCartMaker.sln` in Visual Studio.

## Usage

```bash
MatoSimiMaxCartMaker <input_file.xex>
```

Or during development:

```bash
dotnet run <input_file.xex>
```

### Example

```bash
MatoSimiMaxCartMaker mygame.xex
```

## Operating Modes

### Mode 1: Auto-Scan (Default)

If no `.banks` manifest file exists, the tool automatically scans for bank files:

1. Loads `bank_00.bnk` (mandatory loader)
2. Loads XEX content into sequential banks starting at bank 01
3. Scans directory for additional `bank_nn*.bnk` files
4. Loads found bank files into their respective banks

**Bank file naming**: `bank_nn*.bnk` where `nn` is a 2-character hex bank number (00-7F)

Examples: `bank_00.bnk`, `bank_0F.bnk`, `bank_7F_custom.bnk`

### Mode 2: Manifest (Advanced)

Create a `.banks` file with the same base name as your XEX file:

```
mygame.xex      <- Your XEX file
mygame.banks    <- Bank manifest file
```

The manifest file gives you precise control over file placement:

```
# Format: BANK <hex> <filepath> [offset=<hex>] [length=<hex>] [span=yes]

# Place entire file in bank 10
BANK 10 music.bin

# Place file at specific offset within bank
BANK 20 graphics.bin offset=0x1000

# Place only part of a file
BANK 30 data.bin length=0x0800

# Allow file to span multiple banks
BANK 40 bigdata.bin span=yes

# Multiple files in same bank
BANK 50 header.bin offset=0x0000 length=0x0100
BANK 50 payload.bin offset=0x0100
```

See `example.banks` for a complete reference.

## Manifest File Format

```
BANK <hex> <filepath> [offset=<hex>] [length=<hex>] [span=yes]
```

### Parameters

- **`<hex>`** (required): Bank number in hexadecimal (00-7F)
- **`<filepath>`** (required): Path to file (relative to manifest or absolute)
- **`offset=<value>`** (optional): Starting offset within bank (default: 0)
  - Hex format: `offset=0x1000`
  - Decimal format: `offset=4096`
- **`length=<value>`** (optional): Bytes to read from file (default: entire file)
  - Hex format: `length=0x0800`
  - Decimal format: `length=2048`
- **`span=yes`** (optional): Allow file to span multiple banks (default: no)

### Rules

- Lines starting with `#` are comments
- Empty lines are ignored
- Files must not exceed bank boundaries unless `span=yes` is specified
- Multiple files in the same bank must not overlap
- The tool validates all placements and reports conflicts

## File Structure

### Input Files

- **XEX file**: The main binary content to be included in the cartridge
- **bank_00.bnk**: Mandatory loader bank (must be in same directory as XEX)
- **bank_nn*.bnk** (auto-scan mode): Optional bank files
- **\*.banks** (manifest mode): Optional manifest file for precise control

### Output Files

- **\*.car**: Cartridge file with 16-byte header + 1MB cartridge image
- **MatoSimiMaxCartMaker.log**: Detailed log of the build process

## Cartridge Structure

- **Total size**: 1,048,592 bytes (16 byte header + 1,048,576 byte cartridge)
- **Header format**:
  - Bytes 0-3: 'CART' signature (`43 41 52 54`)
  - Bytes 4-7: Cartridge type in MSB format (`0000004B` = type 75 for AtariMax 8Mbit)
  - Bytes 8-11: ROM checksum in MSB format (calculated automatically)
  - Bytes 12-15: Unused (`00000000`)
- **Bank size**: 8 KB (8,192 bytes)
- **Total banks**: 128 (numbered 00-7F in hexadecimal)

### Bank Layout

- **Bank 00**: Loader bank (from bank_00.bnk)
- **Banks 01+**: XEX binary content (sequential)
- **Custom banks**: Additional files via auto-scan or manifest

### Memory Mapping

Each 8KB bank is mapped to the Atari memory address range **$A000-$BFFF** (40960-49151 decimal). This means:

- When bank 00 is active, its contents appear at $A000-$BFFF in Atari memory
- When bank 01 is active, its contents appear at $A000-$BFFF in Atari memory
- And so on for all 128 banks

The cartridge hardware switches which bank is visible in this memory window. The tool's output shows both:
- **ROM address**: Physical location in the cartridge file (0x000000-0x0FFFFF)
- **Atari address**: Where the data appears in Atari's memory space ($A000-$BFFF)

This is critical for developers to know where their code and data will be accessible when writing software for the cartridge.

## Error Handling

The application will exit with an error if:
- Input XEX file is not found
- Loader bank (bank_00.bnk) is not found
- XEX file is too large to fit in available banks
- A bank file collides with occupied banks
- A file exceeds bank boundary without `span=yes`
- Files overlap within the same bank
- Manifest file has syntax errors

## Logging

All console output is also written to `MatoSimiMaxCartMaker.log` in the same directory as the input XEX file. The log includes:
- Timestamp of build
- All file operations
- Bank allocation details
- Warnings and errors
- Complete bank usage summary

## Output Example (Auto-Scan Mode)

```
Processing XEX file: mygame.xex
Working directory: C:\games\atari

Loading loader bank: bank_00.bnk

Loading XEX content: mygame.xex
XEX file size: 49152 bytes (48.00 KB)

XEX data occupies banks: 01 - 06

*** Auto-scanning for .bnk files (no manifest file found) ***
Searching for additional bank files in: C:\games\atari
Found 2 additional bank file(s)

Loading bank 10: bank_10_music.bnk
Loading bank 20: bank_20_graphics.bnk

Calculated ROM checksum: 0x0034F479
Writing cartridge file: mygame.car
Successfully created cartridge file: C:\games\atari\mygame.car
Total size: 1048592 bytes (16 byte header + 1MB cartridge)

======================================================================
BANK USAGE SUMMARY
======================================================================
Total banks used: 9 / 128
Free banks: 119
Used space: 72.00 KB / 1024 KB

Bank 00 (ROM: 0x000000-0x001FFF, Atari: $A000-$BFFF):
  [loader] bank_00.bnk
    ROM offset: 0x0000 | Length: 8192 bytes (0x2000)
    ROM range: 0x000000-0x001FFF | Atari: $A000-$BFFF
Bank 01 (ROM: 0x002000-0x003FFF, Atari: $A000-$BFFF):
  [XEX data] mygame.xex
    ROM offset: 0x0000 | Length: 8192 bytes (0x2000)
    ROM range: 0x002000-0x003FFF | Atari: $A000-$BFFF
Bank 02 (ROM: 0x004000-0x005FFF, Atari: $A000-$BFFF):
  [XEX data] mygame.xex
    ROM offset: 0x0000 | Length: 8192 bytes (0x2000)
    ROM range: 0x004000-0x005FFF | Atari: $A000-$BFFF
...
Bank 10 (ROM: 0x020000-0x021FFF, Atari: $A000-$BFFF):
  [auto-scan] bank_10_music.bnk
    ROM offset: 0x0000 | Length: 8192 bytes (0x2000)
    ROM range: 0x020000-0x021FFF | Atari: $A000-$BFFF
Bank 20 (ROM: 0x040000-0x041FFF, Atari: $A000-$BFFF):
  [auto-scan] bank_20_graphics.bnk
    ROM offset: 0x0000 | Length: 8192 bytes (0x2000)
    ROM range: 0x040000-0x041FFF | Atari: $A000-$BFFF

======================================================================
Cartridge generation complete!
```

## Output Example (Manifest Mode)

```
Processing XEX file: mygame.xex
Working directory: C:\games\atari

Loading loader bank: bank_00.bnk

Loading XEX content: mygame.xex
XEX file size: 49152 bytes (48.00 KB)

XEX data occupies banks: 01 - 06

*** Using bank manifest file: mygame.banks ***
Loaded 3 entries from manifest

Processing: music.bin
  Target bank: 10, Offset: 0x0000, Length: 4096 bytes
  -> Placed 4096 bytes in bank 10 at offset 0x0000

Processing: graphics_header.bin
  Target bank: 20, Offset: 0x0000, Length: 256 bytes
  -> Placed 256 bytes in bank 20 at offset 0x0000

Processing: graphics_data.bin
  Target bank: 20, Offset: 0x0100, Length: 7936 bytes
  -> Placed 7936 bytes in bank 20 at offset 0x0100

Calculated ROM checksum: 0x0034F479
Writing cartridge file: mygame.car
Successfully created cartridge file: C:\games\atari\mygame.car
Total size: 1048592 bytes (16 byte header + 1MB cartridge)

======================================================================
BANK USAGE SUMMARY
======================================================================
Total banks used: 9 / 128
Free banks: 119
Used space: 72.00 KB / 1024 KB

Bank 00 (ROM: 0x000000-0x001FFF, Atari: $A000-$BFFF):
  [loader] bank_00.bnk
    ROM offset: 0x0000 | Length: 8192 bytes (0x2000)
    ROM range: 0x000000-0x001FFF | Atari: $A000-$BFFF
...
Bank 10 (ROM: 0x020000-0x021FFF, Atari: $A000-$BFFF):
  [manifest] music.bin
    ROM offset: 0x0000 | Length: 4096 bytes (0x1000)
    ROM range: 0x020000-0x020FFF | Atari: $A000-$AFFF
Bank 20 (ROM: 0x040000-0x041FFF, Atari: $A000-$BFFF):
  [manifest] graphics_header.bin
    ROM offset: 0x0000 | Length: 256 bytes (0x0100)
    ROM range: 0x040000-0x0400FF | Atari: $A000-$A0FF
  [manifest] graphics_data.bin
    ROM offset: 0x0100 | Length: 7936 bytes (0x1F00)
    ROM range: 0x040100-0x041FFF | Atari: $A100-$BFFF

======================================================================
Cartridge generation complete!
```

## Tips

1. **Start with auto-scan mode** for simple projects
2. **Use manifest mode** when you need:
   - Precise offset control
   - Multiple files per bank
   - Files that span multiple banks
   - Better organization and documentation
3. **Check the log file** for detailed information about the build
4. **Use comments** in manifest files to document your bank layout
5. **Validate early**: The tool checks all constraints before writing the .car file

## License

This tool is provided as-is for use with AtariMax MaxFlash cartridges.
