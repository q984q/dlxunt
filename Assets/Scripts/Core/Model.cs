// Расчётное ядро не зависит от UnityEngine: его можно тестировать обычным .NET.
using System;
using System.Collections.Generic;

namespace LightCalc
{
    /// <summary>Вектор в метрах: X - длина, Y - ширина, Z - высота.</summary>
    [Serializable]
    public struct V3
    {
        public double x, y, z;
        public V3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public static V3 operator +(V3 a, V3 b) { return new V3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static V3 operator -(V3 a, V3 b) { return new V3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static V3 operator *(V3 a, double k) { return new V3(a.x * k, a.y * k, a.z * k); }
        public double Dot(V3 b) { return x * b.x + y * b.y + z * b.z; }
        public V3 Cross(V3 b) { return new V3(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x); }
        public double Length { get { return Math.Sqrt(Dot(this)); } }
        public V3 Normalized { get { double l = Length; return l < 1e-12 ? new V3(0, 0, -1) : this * (1 / l); } }
    }

    public enum AreaKind { Room = 0, Outdoor = 1 }
    public enum Roof { Flat = 0, Shed = 1, Gable = 2 }
    public enum Layout { CeilingGrid = 0, SportIndoor = 1, Masts = 2 }

    [Serializable]
    public class Fixture
    {
        public V3 position;
        public V3 aim;        // точка, в которую направлена оптическая ось
        public double rotation; // поворот вокруг оси, градусы
        public string luminaire;
    }

    /// <summary>Непрозрачный параллелепипед (колонна, стеллаж). Учитывается только тень.</summary>
    [Serializable]
    public class Obstacle
    {
        public V3 min, max;
        public string name = "Объект";
    }

    /// <summary>Чертёж-подложка: растровый план (base64) и/или линии из DXF. Координаты в метрах.</summary>
    [Serializable]
    public class Underlay
    {
        public string image = "";
        public int pixelWidth, pixelHeight;
        public double metersPerPixel = 0.02;
        public V3 offset;                          // положение левого нижнего угла картинки
        public List<V3> lines = new List<V3>();    // пары точек
    }

    /// <summary>Помещение или площадка со своими настройками.</summary>
    [Serializable]
    public class Area
    {
        public string name = "Помещение";
        public AreaKind kind = AreaKind.Room;
        public Layout layout = Layout.CeilingGrid;
        public double length = 6, width = 4, height = 3;
        public double workPlane = 0.75;
        public Roof roof = Roof.Flat;
        public double ridgeHeight = 4;             // верх крыши; height - высота у карниза
        public List<V3> outline = new List<V3>();  // контур; пусто - прямоугольник length x width
        public Underlay underlay = new Underlay();
        public double mountHeight = 3;
        public double rhoCeiling = 0.7, rhoWalls = 0.5, rhoFloor = 0.2;
        public double maintenance = 0.8;
        public string norm = "";
        public double targetLux = 500, minUniformity = 0.6, maxUgr = 19;
        public int masts = 4;
        public double mastOffset = 5;
        public string luminaire = "";
        public List<Fixture> fixtures = new List<Fixture>();
        public List<Obstacle> obstacles = new List<Obstacle>();

        /// <summary>Копия для пробной расстановки: свои светильники, остальное общее (не изменяется).</summary>
        public Area Trial(string luminaireName)
        {
            var copy = (Area)MemberwiseClone();
            copy.fixtures = new List<Fixture>();
            copy.luminaire = luminaireName;
            return copy;
        }
    }

    [Serializable]
    public class Project
    {
        public string name = "Новый проект";
        public string client = "";
        public List<Area> areas = new List<Area>();
        public List<Price> prices = new List<Price>();

        public double PriceOf(string luminaire)
        {
            foreach (var p in prices)
                if (p.luminaire == luminaire) return p.price;
            return 0;
        }

        public void SetPrice(string luminaire, double value)
        {
            prices.RemoveAll(p => p.luminaire == luminaire);
            prices.Add(new Price { luminaire = luminaire, price = value });
        }
        /// <summary>Загруженные файлы IES/LDT хранятся в проекте, чтобы клиент видел те же расчёты.</summary>
        public List<PhotometryFile> files = new List<PhotometryFile>();
    }

    [Serializable]
    public class Price
    {
        public string luminaire;
        public double price; // тенге за штуку
    }

    [Serializable]
    public class PhotometryFile
    {
        public string name;
        public string text;
    }
}
