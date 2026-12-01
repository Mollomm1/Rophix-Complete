# Coding Standards (HOW TO STRUCTURE THIS)
Every clean code must have a defined structure so you know exactly where to put files and where to look.
This file exists to keep the project maintainable long-term. Please follow this if you want your project to last long and easy to read :D.
This file must be followed in order for pull requests to be approved. Please read `CONTRIBUTING.md` for information on what to do if you want to pull request.
If you fork this or use it in your project, feel free to ignore this. You have been warned.

# Components
Components follow a simple structure.

### `<name>/`
This is the component's root folder. It should contain any utility module for the entry, or other components specific to this component.

### `<name>/index.js`
This is the component's entry file. It should contain the component's default export and use an `export default function`.

## The `components` folder
The `components` folder contains reusable components and is structured as follows:

### `components/common/`
This folder contains components that are shared across 2 or more pages.
For example, if `/games` and `/users/1/profile` both use the same games scroller component, it belongs in `components/common`.

### `components/layout/`
This folder contains base layout components such as the navbar, sidenav, etc.
For example, if every wrapped page uses the same navbar component, it belongs in `components/layout`.

# Views
The `views` folder contains pages and uses the following structure:

### `views/<name>/`
Each view contains the entire page and its page-specific components.

* `views/<name>/index.js`: The page itself.
* `views/<name>/components/`: Components that are unique to the page. These should follow the component guidelines specified above.

Components inside a view's `components` folder should only be used by that view. If a component is needed by 2 or more pages, it should be moved to `components/common`.

# Assets
The `assets` folder contains the frontend's assets and uses the following structure:

### `assets/images/`
This folder contains the frontend's images and **should** be cleanly separated.  
Separation wont be explaned in this guide but just try keep it minimally inflated. Separate page-specific images where they fit best.  

## `assets/fonts/`
This folder contains the frontend's fonts. You dont really have to modify this unless you want to add custom fonts or modify the current `Gotham` font.  
Since this folder is rarely used, structure isnt really necessary. But if you want to structure it, follow this:  

### `fonts/<weight>/<name>.[woff(2)/ttf/otf]`
This is how you should structure a font.

# Stylesheets
The `styles` folder contains the frontend's stylesheets, which style the page galore. It uses the following structure:

### `styles/base/`
This folder contains layout specific stylesheets, such as the ones used by the navbar. Similar to the `components/layout` concept.

### `styles/pages/<page name>/`
This folder contains the stylesheets specific to `<page name>`, such as ones used by just 1 page.

### `styles/common/`
This folder contains stylesheets that are common to 2 or more pages. 

### `styles/global.css`
This stylesheet is included in every page, including unwrapped pages. It contains global style rules that should apply to every page.