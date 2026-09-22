# VDimensions.Sbom

This repository contains a currated list of MSBuild targets which would manage package dependencies for various .NET libraries.  

## Foreword

As .NET changes and many commonly used libraries may become obsolete, or switch to different packages for different target frameworks.

It becomes a pain to maintain multiple projects with similar setup that require complex package resolution. A good example is `Microsoft.AspNetCore` which has accomodated significant changes and package deprecations across its versions.

Further, with the increasing threat that security vulnerabilities present, making sure your project does not reference a vulnerable version of a dependency is cricual.

At VDimensions, we identified this maintainability struggle and came up with a solution, which is de-facto __this project__.

## The Problem

Normally, one would use the `<PackageReference Include="SomePackage" Version="Version" />` instruction to add a nuget package to a project. Looks simple, and it should not be any harder.

However, if you develop libraries, or in your attempt to keep up with the latest developments of `dotnet`, you may need to multi-target your projects. This is where you may end up in scenarios where the `PackageReference` is inapropriate (e.g. if you need to target `netstandard1.0` and `net6.0`, and `SomePackage` does not support the former at all). Or, you may need to use different `Version`, again, depending on the different target framework.

A potential solution would be to increase your knowledge of how MSBuild works, and use MSBuild conditional syntax to conditionally reference a dependency, or dynamically determine its version. This may seem as too much struggle to some, and that is justified -- making a single dependency work should't waste someone's day. With a growing number of dependencies requiring attention, a project could end up becoming a minefield of MSBuild "hacks".

## The Solution

We wanted to make referencing a package to a project simple and inthuitive as it was meant to be, while providing you with some decent degree of automation to package version selection.

What you need to do is to reference a dedicated `VDimensions.Sbom` wrapper of your intended package __instead__ of referencing the package itself directly. The wrapper will automatically adjust for every target framework you may use, because it supports multi-targeting out-of-the-box.

### How to Use

1. Use __centralized package management__ for your projects, utilizing `Directory.Build.targets`.
2. Identify which of dependencies you have are supported by the `VDimensions.Sbom` project.
3. Include the dependency packages in the `Directory.Build.targets` file like this:

   ```xml
   <PackageReference Version="*" Include="VDimensions.Sbom.<YOUR_PACKAGE_IDENTIFIER>" PrivateAssets="all" />
   ```

   Substitute `YOUR_PACKAGE_IDENTIFIER` with the name of the package you're targetting, for example `Newtonsoft.Json`. You should end up having:

   ```xml
   <PackageReference Version="*" Include="VDimensions.Sbom.Newtonsoft.Json" PrivateAssets="all" />
   ```

4. In your concrete project(s) that use `Newtonsoft.Json`, simply add `<PackageReference Include="VDimensions.Sbom.Newtonsoft.Json" />`, __without specifying a version__, as is expected by projects that use centralized package management.

#### Key Observations

- The wrapper uses a wildcard `Version="*"` -- this makes sure you always get the newest `VDimensions.Sbom` wrapper.
- The package reference uses `Include` not `Update`. `Update` is usually perscribed in the typical examples and most tutorials, but here it __must not__ be used.
- The package reference specifies `PrivateAssets="all"`. If you build a package from your project, the wrapper will ot come along as a dependency because of this setting.

#### What Happens Under the Hoood

- From the above example, your `Diectory.Build.targets` will install a small nuget package called `VDimensions.Sbom.Newtonsoft.Json`.  
- This package contains only MSBuild targets that are injected into your project based on the TFM they use.
- Based on the project type, and the TFM used by each of your projects, the injected target will decide which version of `Newtonsoft.Json` is __the most _appropriate___ and will pick it up for you.
- The decision for which version is __the most _appropriate___ is made as follows:
  - if your proejct is a library, the lowest<sup>[1]</sup> version that supports the TFM is selected. This maximizes the compatiblity of your library.
  - if your project is not a library, the highest<sup>[2]</sup> version supported by the TFM is selected. This ensures the final product uses up-to-date dependencies potentially containing the latest bug-fixes and security patches.
  - Deprecated and vulnerable versions are not being used for either case.  
- __Important!__ If the TFM does not support the package, and your project file contains a package reference to it, you will usually get a build error, and an error during `dotnet restore`. With the `VDimensions.Sbom` wrapper in place, that package refence will be invalidated by the injected target and will not produce errors, but it will also no longer carry the dependency. This behavior is intentional, because if you package your project, the offening dependency will not come along with it and it will not break the projects that consume your package.

## A Word On Licensing

The packages offered by this project are using the `Apache 2.0` license mostly. This license applies __only__ to the `VDimensions.Sbom` wrapper. The wrapped package itself is still released under its own license. Copyright law requires that the wrapper's license is compatible with the wrapped dependency, and we are doing our best to stay compliant.  

That is why we provide wrappers to open-source packages using compatible licenses. Most open-source dependencies would be compatible with the `Apache 2.0` which makes it our top choice. Strong copy-left packages (e.g. GPL- or LGPL-licensed ones), however, must be wrapped with such a copyleft license as well.  

At some point in time, the developers of a wrapped package may have decide to switch to a different license, therefore the wrapper could be pointing to versions of their package that have different licensing. In such scenarios, the wrapper need to appear as dual-licensed in order to stay compliant, or use a specific third type of license that provides compliance.  

____
<sup>1</sup> The _lowest_ suitable version is part of the injected target and reflects the status-quo at the time the `VDimensions.Sbom` wrapper was built.  
We produce fresh builds of the supported wrappers periodically to ensure vulnerable and deprecated versions are avoided.  

<sup>2</sup> The _highest_ suitable version is part of the injected target and reflects the status-quo at the time the `VDimensions.Sbom` wrapper was built.  
We produce fresh builds of the supported wrappers periodically to ensure vulnerable and deprecated versions are avoided.  
