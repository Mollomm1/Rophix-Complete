local tg = game:GetService("ThumbnailGenerator")
local p = Instance.new("Part")
p.Parent = workspace
local ok = pcall(function() tg:Click("PNG", 32, 32, true) end)
p:Destroy()
if not ok then error("click not ready") end
return "rophix-ok"
