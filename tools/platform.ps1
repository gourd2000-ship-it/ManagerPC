function Get-DeviceManagementState {
    try {
        if (!('ManagerPC.NativeManagement' -as [type])) {
            Add-Type -ErrorAction Stop -Namespace ManagerPC -Name NativeManagement -MemberDefinition @'
            [System.Runtime.InteropServices.DllImport("MDMRegistration.dll", ExactSpelling = true)]
            public static extern int IsDeviceRegisteredWithManagement(
                out bool registered, uint length, System.IntPtr userName);
'@
        }
        $registered = $false
        $result = [ManagerPC.NativeManagement]::IsDeviceRegisteredWithManagement(
            [ref]$registered, 0, [IntPtr]::Zero)
        if ($result -ne 0) { return 'Unknown' }
        if ($registered) { return 'Enrolled' }
        return 'NotEnrolled'
    } catch { return 'Unknown' }
}

function Get-ManagerPCPlatform {
    $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop
    $computer = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop
    $cpu = Get-CimInstance -ClassName Win32_Processor -ErrorAction Stop | Select-Object -First 1
    # OperatingSystemSKU is independent of the Windows display language.
    $edition = switch ([int]$os.OperatingSystemSKU) {
        48  { 'Pro' }
        49  { 'Pro N' }
        121 { 'Education' }
        122 { 'Education N' }
        164 { 'Pro Education' }
        165 { 'Pro Education N' }
        default { 'Other' }
    }
    $architecture = switch ([int]$cpu.Architecture) {
        9 { 'x64' }
        12 { 'ARM64' }
        default { 'Other' }
    }
    $windows11 = $os.ProductType -eq 1 -and [int]$os.BuildNumber -ge 22000
    $chrome = 'HKLM:\SOFTWARE\Policies\Google\Chrome'
    $chromePolicy = Test-Path -LiteralPath $chrome
    $chromeEnrollment = (Test-Path -LiteralPath 'HKLM:\SOFTWARE\Google\Chrome\Enrollment') -or
        ($chromePolicy -and $null -ne (Get-ItemProperty -LiteralPath $chrome).CloudManagementEnrollmentToken)
    [pscustomobject]@{
        Windows = $os.Caption
        Build = $os.BuildNumber
        Edition = $edition
        Architecture = $architecture
        Windows11X64 = ($windows11 -and $architecture -eq 'x64')
        TargetPlatform = ($windows11 -and $architecture -eq 'x64' -and $edition -ne 'Other')
        DomainJoined = $computer.PartOfDomain
        Mdm = Get-DeviceManagementState
        ChromeMachinePolicyPresent = $chromePolicy
        ChromeEnrollmentRegistryHint = $chromeEnrollment
    }
}

function Assert-LocalPolicyControl {
    $platform = Get-ManagerPCPlatform
    # Get-AppLockerPolicy cannot see AppLocker rules deployed through the MDM CSP.
    if ($platform.Mdm -ne 'NotEnrolled') {
        throw "MDM status: $($platform.Mdm). Local policy changes are unavailable. Use observation mode."
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    $ErrorActionPreference = 'Stop'
    [Console]::OutputEncoding = [Text.Encoding]::UTF8
    Get-ManagerPCPlatform | ConvertTo-Json -Compress
}
