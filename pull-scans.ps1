# Copies scans and videos recorded on the phone into .\recordings (needs USB or wireless debugging).
$adb = "C:\Program Files\Unity\Hub\Editor\6000.6.4f1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
& $adb pull /sdcard/Android/data/com.terrainx.capture/files/recordings "$PSScriptRoot"
