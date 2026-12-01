# ROPHIX Frontend
The frontend for the ROPHIX project.

ROPHIX is a 2021E (Aims for the exact date of 08/01/2021 **DD/MM/YYYY**) ROBLOX revival focused on being as compatible with ROBLOX as possible. This repository contains an accurate recreation of the 2021 ROBLOX frontend, including its layout, components, styling, and basically everything.

## Building
You can build the project with the following guide:

1. **Installing packages**  
Run the following `npm install`

From here there are 2 routes:

2. **Starting the development server**  
Run the following `npm run dev` - this launches a web server at [`localhost:4200`](http://localhost:4200/) which uses placeholder values.

**OR**

2. **Building the project**  
Run the following `npm run build`  
Since this is made for ROPHIX, it will attempt to build at `<project root (rophix-frontend, the folder where this README is at)>/../rophix-project/Roblox/Roblox.Website/webpack/` **OR** `<project root>/../Roblox/Roblox.Website/webpack`. If you have files there, back them up before building. If the folder is not found, it will default to `<project root>/dist/`; You can change this behaviour in [`webpack.config.js`](webpack.config.js).

3. **Hosting**  
To host the newly built project, you can either use the ROPHIX Backend or write your own compatible backend. Just read the project's source code.

## Development
The frontend is built with React and Webpack.  
See [`CODE_STANDARDS.md`](CODE_STANDARDS.md) for the project's structure and coding standards.  
See [`CONTRIBUTING.md`](CONTRIBUTING.md) for information on contributing to the project.  

## License
This project is licensed under the WTFPL (DO WHAT THE FUCK YOU WANT TO Public License). See [`LICENSE`](LICENSE) for the full license text.

<sub><sub>ROBLOX is a trademark of Roblox Corporation. ROPHIX is not endorsed by, affiliated with, or otherwise associated with Roblox Corporation. please don't DMCA us, ROBLOX.</sub></sub>
