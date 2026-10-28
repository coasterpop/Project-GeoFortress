"""GPT6: isolated PCSX2 data folder for GS-only comparisons; keep owner config intact."""
import configparser
from pathlib import Path

root=Path(__file__).resolve().parents[2]
installation=Path('D:/emulators/sony playstation 2/pcsx2')
work=root/'generated/pcsx2_native_replay'
(work/'PCSX2/inis').mkdir(parents=True,exist_ok=True)
(work/'snaps').mkdir(exist_ok=True)
(work/'sw_frames').mkdir(exist_ok=True)
config=configparser.ConfigParser(interpolation=None,strict=False)
config.optionxform=str
config.read(installation/'inis/PCSX2.ini',encoding='utf-8-sig')
game=configparser.ConfigParser(interpolation=None,strict=False)
game.optionxform=str
game.read(installation/'gamesettings/SLUS-21567_C3F67CAF.ini',encoding='utf-8-sig')
for key,value in game.items('EmuCore/GS'):
    config['EmuCore/GS'][key]=value
config['UI']['StartFullscreen']='false'
config['UI']['SetupWizardIncomplete']='false'
config['UI']['ConfirmShutdown']='false'
config['UI']['RenderToSeparateWindow']='false'
config['EmuCore']['EnablePINE']='false'
config['MemoryCards']['Slot1_Enable']='false'
config['MemoryCards']['Slot2_Enable']='false'
config['EmuCore/GS']['ScreenshotSize']='2' # raw internal size, no screenshot resize
# Capture GS output textures directly, without a visible window or a resizer.
config['EmuCore/GS'].update({'dump':'true','savef':'true','save':'false',
    'DumpGSData':'true','SaveFrame':'true','SaveRT':'false','SaveTexture':'false','SaveDepth':'false',
    'savet':'false','savez':'false','SaveFrameStart':'0','SaveFrameCount':'1',
    'SaveDrawCount':'-1','SaveFrameBy':'1','SaveDrawBy':'1',
    'SWDumpDirectory':str(work/'sw_frames'),'HWDumpDirectory':str(work/'sw_frames')})
config['Folders']['Snapshots']=str(work/'snaps')
config['Folders']['Bios']=str((installation/config['Folders']['Bios']).resolve())
with (work/'PCSX2/inis/PCSX2.ini').open('w',encoding='utf-8') as output:config.write(output)
print(f'GPT6: isolated replay config: {work}; screenshots at native internal size')
