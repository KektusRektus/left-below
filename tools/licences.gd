# Prints the notices that have to come with a build: the engine's and those of the libraries in it.
# godot --headless --script tools/licences.gd -- file.txt
extends SceneTree

func _init() -> void:
	var out := FileAccess.open(OS.get_cmdline_user_args()[0], FileAccess.WRITE)
	out.store_string("GODOT ENGINE\n\n" + Engine.get_license_text() + "\n\nLIBRARIES IN THE ENGINE\n")
	for part: Dictionary in Engine.get_copyright_info():
		out.store_string("\n" + part["name"] + "\n")
		for p: Dictionary in part["parts"]:
			for c: String in p["copyright"]:
				out.store_string("  (c) " + c + "\n")
			out.store_string("  Licence: " + p["license"] + "\n")
	var texts := Engine.get_license_info()
	for id: String in texts:
		out.store_string("\n---- " + id + "\n" + texts[id] + "\n")
	out.close()
	quit()
