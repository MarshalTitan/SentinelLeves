# Update version fields only in the exact unsigned, previously released assembly.
# The output is pinned separately by the release script.
function Set-LevesVersion {
    param([Parameter(Mandatory)][string] $AssemblyPath)
    $before = '0.1.1.7'
    $after = '0.1.1.8'
    $file = (Resolve-Path -LiteralPath $AssemblyPath).Path
    $old = [IO.File]::ReadAllBytes($file)
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($old)) -ne '0DEDE98C49C158558C9CBCF20317B8E83EB7B931C614D8CC612E2892029926DA') {
        throw 'Expected the unmodified v0.1.1.7 release DLL'
    }
    $pe = [Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new($old, $false))
    $updated = $old.Clone()
    try {
        $m = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        $ad = $m.GetAssemblyDefinition()
        if ($m.GetString($ad.Name) -cne 'SentinelLeves' -or $ad.Version.ToString() -ne $before -or
            !$ad.PublicKey.IsNil -or $pe.PEHeaders.PEHeader.CertificateTableDirectory.Size -ne 0 -or
            $pe.PEHeaders.CorHeader.StrongNameSignatureDirectory.Size -ne 0) {
            throw 'Unexpected assembly identity or signature'
        }
        # ECMA-335 II.22.2 Assembly table, RevisionNumber.
        $meta = $pe.PEHeaders.MetadataStartOffset
        $row = [Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetTableMetadataOffset($m, [Reflection.Metadata.Ecma335.TableIndex]::Assembly)
        $updated[$meta + $row + 10] = 8
        # AssemblyFileVersionAttribute and AssemblyInformationalVersionAttribute share a blob.
        $heap = [Reflection.Metadata.Ecma335.MetadataReaderExtensions]::GetHeapMetadataOffset($m, [Reflection.Metadata.Ecma335.HeapIndex]::Blob)
        $found = 0
        foreach ($attr in $ad.GetCustomAttributes()) {
            $a = $m.GetCustomAttribute($attr)
            if ($a.Constructor.Kind -ne 'MemberReference') { continue }
            $c = $m.GetMemberReference([Reflection.Metadata.MemberReferenceHandle]$a.Constructor)
            if ($c.Parent.Kind -ne 'TypeReference') { continue }
            $type = $m.GetTypeReference([Reflection.Metadata.TypeReferenceHandle]$c.Parent)
            if ($m.GetString($type.Name) -notin @('AssemblyFileVersionAttribute','AssemblyInformationalVersionAttribute')) { continue }
            $payload = $m.GetBlobBytes($a.Value)
            if ([Convert]::ToHexString($payload) -cne '010007302E312E312E370000') { throw 'Unexpected version attribute' }
            $offset = [Reflection.Metadata.Ecma335.MetadataTokens]::GetHeapOffset($a.Value)
            $updated[$meta + $heap + $offset + 10] = [byte][char]'8'
            $found++
        }
        if ($found -ne 2) { throw 'Missing or extra version attribute' }

        # VS_FIXEDFILEINFO and its three UTF-16 string fields, inside .rsrc only.
        $rsrc = $pe.PEHeaders.SectionHeaders | Where-Object Name -EQ '.rsrc'
        $range = [Text.Encoding]::Latin1.GetString($old, $rsrc.PointerToRawData, $rsrc.SizeOfRawData)
        $fixed = $range.IndexOf([Text.Encoding]::Latin1.GetString([byte[]]@(189,4,239,254,0,0,1,0)), [StringComparison]::Ordinal)
        if ($fixed -lt 0) { throw 'Missing Win32 version information' }
        foreach ($revision in @(12,20)) {
            $offset = $rsrc.PointerToRawData + $fixed + $revision
            if ([BitConverter]::ToUInt16($old,$offset) -ne 7) { throw 'Unexpected Win32 version' }
            $updated[$offset] = 8
        }
        $pattern = [Text.Encoding]::Latin1.GetString([Text.Encoding]::Unicode.GetBytes($before))
        $fields = [Regex]::Matches($range,[regex]::Escape($pattern))
        if ($fields.Count -ne 3) { throw 'Unexpected version field count' }
        foreach ($field in $fields) {
            $updated[$rsrc.PointerToRawData + $field.Index + 12] = [byte][char]'8'
        }
        $changes = 0
        for ($i = 0; $i -lt $old.Length; ++$i) {
            if ($old[$i] -eq $updated[$i]) { continue }
            if ($i -lt $meta -or $old[$i] -notin @(7,55) -or $updated[$i] -ne $old[$i]+1) { throw 'Unexpected non-version change' }
            $changes++
        }
        if ($changes -ne 7) { throw 'Unexpected changed byte count' }
        $check = [Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new($updated, $false))
        try {
            $newMeta = [Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($check)
            if ($newMeta.GetAssemblyDefinition().Version.ToString() -ne $after) { throw 'Failed to set assembly version' }
            $verified = 0
            foreach ($handle in $m.MethodDefinitions) {
                $rva = $m.GetMethodDefinition($handle).RelativeVirtualAddress
                if ($rva -eq 0) { continue }
                $a = [Reflection.Metadata.PEReaderExtensions]::GetMethodBody($pe, $rva)
                $b = [Reflection.Metadata.PEReaderExtensions]::GetMethodBody($check, $rva)
                if ($a.Size -ne $b.Size -or [Convert]::ToHexString($a.GetILBytes()) -cne [Convert]::ToHexString($b.GetILBytes())) {
                    throw 'Method body differs from the verified release'
                }
                $verified++
            }
            Write-Host "Verified $verified unchanged Leves method bodies and seven version-byte changes."
        } finally { $check.Dispose() }
    } finally { $pe.Dispose() }
    [IO.File]::WriteAllBytes($file,$updated)
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($file)
    if ([Reflection.AssemblyName]::GetAssemblyName($file).Version.ToString() -ne $after -or
        $version.FileVersion -ne $after -or $version.ProductVersion -ne $after) {
        throw 'Unexpected final assembly or file version'
    }
}
