local r = _G.__rophix
if not r then return "__pending" end
if not r[1] then return "__error", tostring(r[2]) end
return unpack(r, 2, r.n)
