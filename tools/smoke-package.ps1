[CmdletBinding()]
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference='Stop'
$base=(Resolve-Path -LiteralPath $Folder).Path
$expectedIds = (Get-Content -LiteralPath "$base\config\sites.json" -Raw -Encoding UTF8 | ConvertFrom-Json).sites.id
$info=New-Object System.Diagnostics.ProcessStartInfo
$info.FileName="$base\Service\ManagerPC.Service.exe"
$info.Arguments='--preview'
$info.UseShellExecute=$false
$info.CreateNoWindow=$true
$info.RedirectStandardInput=$true
$info.RedirectStandardOutput=$true
$info.RedirectStandardError=$true
$hostProcess=[Diagnostics.Process]::Start($info)
try {
    $greeting=$hostProcess.StandardOutput.ReadLineAsync()
    if(!$greeting.Wait(10000) -or $greeting.Result -notlike 'ManagerPC preview*'){throw 'Preview host did not start'}
    if($hostProcess.HasExited){throw 'Preview stopped.'}
    $sid=[Security.Principal.WindowsIdentity]::GetCurrent().User
    foreach($role in @('Child','Parent')){
        $name="ManagerPC.Approval.$role.v1.Preview.$($sid.Value)"
        $client=[IO.Pipes.NamedPipeClientStream]::new('.',$name,[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous,[Security.Principal.TokenImpersonationLevel]::Identification)
        try{
            $client.Connect(3000)
            $message=[Text.Encoding]::UTF8.GetBytes('{"action":"status"}')
            $client.Write([BitConverter]::GetBytes($message.Length),0,4)
            $client.Write($message,0,$message.Length)
            $reader=[IO.BinaryReader]::new($client)
            $size=$reader.ReadInt32()
            if($size -lt 1 -or $size -gt 65536){throw 'Bad response length'}
            $result=[Text.Encoding]::UTF8.GetString($reader.ReadBytes($size)) | ConvertFrom-Json
            if($result.enforcing -ne $false -or $result.configured -ne $false -or $result.mode -ne 'Waiting'){throw 'Unexpected preview state'}
            if(Compare-Object $expectedIds $result.sites.id){throw 'Preview sites differ from the packaged configuration'}
            "$role preview channel OK"
        }finally{$client.Dispose()}
    }
}finally{
    if(!$hostProcess.HasExited){
        $hostProcess.StandardInput.WriteLine('stop')
        if(!$hostProcess.WaitForExit(5000)){$hostProcess.Kill();throw 'Preview failed graceful stop'}
    }
    if($hostProcess.ExitCode){throw $hostProcess.StandardError.ReadToEnd()}
    $hostProcess.Dispose()
}
