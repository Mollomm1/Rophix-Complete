#pragma once
// just enough json for the anticheat api: parse objects/arrays/strings/numbers/bools, escape strings for requests
#include <cctype>
#include <cstdio>
#include <cstdlib>
#include <map>
#include <memory>
#include <string>
#include <string_view>
#include <vector>

namespace rbx::json {

struct Value
{
	enum class Kind { Null, Bool, Number, String, Array, Object } kind = Kind::Null;
	bool b = false;
	double n = 0;
	std::string s;
	std::vector<Value> items;
	std::map<std::string, Value> fields;

	const Value& operator[](const std::string& key) const
	{
		static const Value none;
		auto it = fields.find(key);
		return it == fields.end() ? none : it->second;
	}
	std::string Str(std::string fallback = {}) const { return kind == Kind::String ? s : fallback; }
	double Num(double fallback = 0) const { return kind == Kind::Number ? n : fallback; }
	std::vector<std::string> Strings() const
	{
		std::vector<std::string> out;
		for (auto& v : items) if (v.kind == Kind::String) out.push_back(v.s);
		return out;
	}
};

namespace detail {
struct Parser
{
	std::string_view t;
	size_t i = 0;
	bool ok = true;

	void Ws() { while (i < t.size() && (t[i] == ' ' || t[i] == '\t' || t[i] == '\r' || t[i] == '\n')) i++; }
	bool Eat(char c) { Ws(); if (i < t.size() && t[i] == c) { i++; return true; } return false; }

	static void Utf8(std::string& o, unsigned cp)
	{
		if (cp < 0x80) o += (char)cp;
		else if (cp < 0x800) { o += (char)(0xC0 | (cp >> 6)); o += (char)(0x80 | (cp & 0x3F)); }
		else if (cp < 0x10000) { o += (char)(0xE0 | (cp >> 12)); o += (char)(0x80 | ((cp >> 6) & 0x3F)); o += (char)(0x80 | (cp & 0x3F)); }
		else { o += (char)(0xF0 | (cp >> 18)); o += (char)(0x80 | ((cp >> 12) & 0x3F)); o += (char)(0x80 | ((cp >> 6) & 0x3F)); o += (char)(0x80 | (cp & 0x3F)); }
	}

	std::string Str()
	{
		std::string o;
		if (!Eat('"')) { ok = false; return o; }
		while (i < t.size() && t[i] != '"')
		{
			char c = t[i++];
			if (c != '\\') { o += c; continue; }
			if (i >= t.size()) break;
			char e = t[i++];
			switch (e)
			{
			case 'n': o += '\n'; break;
			case 't': o += '\t'; break;
			case 'r': o += '\r'; break;
			case 'b': o += '\b'; break;
			case 'f': o += '\f'; break;
			case 'u':
			{
				if (i + 4 > t.size()) { ok = false; return o; }
				unsigned cp = std::strtoul(std::string(t.substr(i, 4)).c_str(), nullptr, 16);
				i += 4;
				if (cp >= 0xD800 && cp < 0xDC00 && i + 6 <= t.size() && t[i] == '\\' && t[i + 1] == 'u')
				{
					unsigned lo = std::strtoul(std::string(t.substr(i + 2, 4)).c_str(), nullptr, 16);
					i += 6;
					cp = 0x10000 + ((cp - 0xD800) << 10) + (lo - 0xDC00);
				}
				Utf8(o, cp);
				break;
			}
			default: o += e;
			}
		}
		if (i >= t.size()) ok = false; else i++;
		return o;
	}

	Value Parse(int depth = 0)
	{
		Value v;
		Ws();
		if (i >= t.size() || depth > 32) { ok = false; return v; }
		char c = t[i];
		if (c == '{')
		{
			i++;
			v.kind = Value::Kind::Object;
			if (Eat('}')) return v;
			do
			{
				auto k = Str();
				if (!Eat(':')) { ok = false; return v; }
				v.fields[k] = Parse(depth + 1);
			} while (ok && Eat(','));
			if (!Eat('}')) ok = false;
		}
		else if (c == '[')
		{
			i++;
			v.kind = Value::Kind::Array;
			if (Eat(']')) return v;
			do v.items.push_back(Parse(depth + 1)); while (ok && Eat(','));
			if (!Eat(']')) ok = false;
		}
		else if (c == '"') { v.kind = Value::Kind::String; v.s = Str(); }
		else if (t.substr(i, 4) == "true") { v.kind = Value::Kind::Bool; v.b = true; i += 4; }
		else if (t.substr(i, 5) == "false") { v.kind = Value::Kind::Bool; i += 5; }
		else if (t.substr(i, 4) == "null") i += 4;
		else
		{
			size_t start = i;
			while (i < t.size() && (std::isdigit((unsigned char)t[i]) || t[i] == '-' || t[i] == '+' || t[i] == '.' || t[i] == 'e' || t[i] == 'E')) i++;
			if (start == i) { ok = false; return v; }
			v.kind = Value::Kind::Number;
			v.n = std::strtod(std::string(t.substr(start, i - start)).c_str(), nullptr);
		}
		return v;
	}
};
} // namespace detail

// bad json gives a Null value
inline Value Parse(std::string_view text)
{
	detail::Parser p{ text };
	auto v = p.Parse();
	return p.ok ? v : Value{};
}

// "quoted and escaped" for building request bodies
inline std::string Quote(std::string_view s)
{
	std::string o = "\"";
	for (unsigned char c : s)
	{
		switch (c)
		{
		case '"': o += "\\\""; break;
		case '\\': o += "\\\\"; break;
		case '\n': o += "\\n"; break;
		case '\r': o += "\\r"; break;
		case '\t': o += "\\t"; break;
		default:
			if (c < 0x20) { char b[8]; snprintf(b, sizeof b, "\\u%04x", c); o += b; }
			else o += (char)c;
		}
	}
	return o + "\"";
}

} // namespace rbx::json
