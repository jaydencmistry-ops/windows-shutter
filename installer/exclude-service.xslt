<?xml version="1.0" encoding="utf-8"?>
<!-- Copyright (c) 2026 Jayden Mistry. All rights reserved. -->
<!-- Drops Shutter.Service.exe from the harvested files: Package.wxs installs it with the service. -->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:wix="http://wixtoolset.org/schemas/v4/wxs">
  <xsl:output method="xml" indent="yes" />
  <xsl:key name="svc" match="wix:Component[wix:File[contains(@Source, 'Shutter.Service.exe')]]" use="@Id" />
  <xsl:template match="@*|node()"><xsl:copy><xsl:apply-templates select="@*|node()" /></xsl:copy></xsl:template>
  <xsl:template match="wix:Component[key('svc', @Id)]" />
  <xsl:template match="wix:ComponentRef[key('svc', @Id)]" />
</xsl:stylesheet>
